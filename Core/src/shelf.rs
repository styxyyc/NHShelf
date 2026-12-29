//! Public shelf exchange. Only selected fields cross the boundary, never a native book or account.
use crate::catalog::owned;
use serde::{Deserialize, Serialize};
use serde_json::Value;
use std::{collections::BTreeMap, ffi::c_char};

#[derive(Serialize, Deserialize, PartialEq, Eq, PartialOrd, Ord, Clone, Copy)]
#[serde(rename_all = "lowercase")]
enum Field {
    Reading,
    Favorite,
    Later,
}

#[derive(Serialize, Deserialize, Clone, PartialEq)]
struct Position {
    page: u32,
    furthest: u32,
    total: u32,
}

#[derive(Serialize, Deserialize, Clone, PartialEq)]
#[serde(untagged)]
enum Data {
    Position(Position),
    Flag(bool),
    Deleted,
}

#[derive(Serialize, Deserialize, Clone, PartialEq)]
struct Change {
    work: String,
    edition: String,
    field: Field,
    revision: u64,
    device: String,
    value: Data,
    #[serde(default, skip_serializing_if = "BTreeMap::is_empty")]
    extensions: BTreeMap<String, Value>,
}

#[derive(Serialize, Deserialize)]
struct Shelf {
    version: u32,
    profile: String,
    records: Vec<Change>,
}

type Key = (String, String, Field);
type Index = BTreeMap<Key, Change>;

fn identifier(s: &str) -> bool {
    !s.is_empty()
        && s.len() <= 128
        && s.bytes()
            .all(|b| b.is_ascii_alphanumeric() || b"-_".contains(&b))
}

// V1 readers already preserve extensions. A late reset can split two positions
// merged earlier, so retain the revision of each still relevant high water mark.
const WATERMARK: &str = "nhReadingV1";
#[derive(Default, Serialize, Deserialize)]
struct Watermark {
    reset: u64,
    peaks: Vec<(u64, u32)>,
}
impl Change {
    fn take_marks(&mut self) -> Option<Watermark> {
        let mut state = match self.extensions.remove(WATERMARK) {
            None => Watermark::default(),
            Some(v) => serde_json::from_value(v).ok()?,
        };
        match &self.value {
            Data::Deleted => {
                return Some(Watermark {
                    reset: self.revision,
                    peaks: vec![],
                })
            }
            Data::Position(p) => {
                if state.reset >= self.revision
                    || state.peaks.iter().any(|&(r, h)| {
                        r <= state.reset || r > self.revision || h == 0 || h > p.total
                    })
                {
                    return None;
                }
                let old = state.peaks.iter().map(|&(_, h)| h).max().unwrap_or(0);
                // Native exporters copy extensions to the next revision. Do not
                // re-date an inherited maximum when only the current page moved.
                let high = if p.furthest > old { p.furthest } else { p.page };
                state.peaks.push((self.revision, high));
            }
            _ => return None,
        }
        Some(state)
    }
    fn put_marks(&mut self, mut state: Watermark) {
        if let Data::Position(p) = &mut self.value {
            state.peaks.sort_unstable_by(|a, b| b.cmp(a));
            let mut high = 0;
            state.peaks.retain(|&(r, h)| {
                if r <= state.reset || h <= high {
                    return false;
                }
                high = h;
                true
            });
            p.furthest = high;
            if state.peaks.len() == 1 {
                state.peaks.clear()
            }
        } else {
            state.reset = self.revision;
            state.peaks.clear();
        }
        if state.reset > 0 || !state.peaks.is_empty() {
            self.extensions
                .insert(WATERMARK.into(), serde_json::json!(state));
        }
    }

    fn valid(&self) -> bool {
        if !identifier(&self.work)
            || !identifier(&self.edition)
            || !identifier(&self.device)
            || self.revision == 0
            || self.revision > 9_007_199_254_740_991
        {
            return false;
        }
        match (&self.field, &self.value) {
            (_, Data::Deleted) => true,
            (Field::Reading, Data::Position(p)) => {
                p.page > 0 && p.page <= p.furthest && p.furthest <= p.total && p.total <= 20000
            }
            (Field::Favorite | Field::Later, Data::Flag(true)) => true,
            _ => false,
        }
    }

    // Revisions are per-field Lamport counters. A concurrent removal beats a reorder.
    fn merge(&mut self, mut other: Self) -> Option<()> {
        let order = |c: &Self| (c.revision, c.value == Data::Deleted, c.device.clone());
        if order(&other) > order(self) {
            std::mem::swap(self, &mut other)
        }
        if self.field == Field::Reading {
            if let (Data::Position(a), Data::Position(b)) = (&self.value, &other.value) {
                if a.total != b.total {
                    return None;
                }
            }
            let mut state = self.take_marks()?;
            let incoming = other.take_marks()?;
            state.reset = state.reset.max(incoming.reset);
            state.peaks.extend(incoming.peaks);
            self.put_marks(state);
        }
        let same_event = order(self) == order(&other);
        // Preserve platform metadata even when another device wins the position.
        for (key, value) in other.extensions {
            if let Some(saved) = self.extensions.get(&key) {
                if same_event && saved != &value {
                    return None;
                }
            } else {
                self.extensions.insert(key, value);
            }
        }
        if same_event {
            // The same event may already have merged a higher reading watermark.
            if let (Data::Position(here), Data::Position(there)) = (&self.value, &mut other.value) {
                there.furthest = here.furthest;
            }
            if self.value != other.value {
                return None;
            }
        }
        Some(())
    }
}

fn index(records: Vec<Change>) -> Option<Index> {
    let mut by_key = Index::new();
    for mut c in records {
        if !c.valid() {
            return None;
        }
        if c.field == Field::Reading {
            let state = c.take_marks()?;
            c.put_marks(state);
        }
        let key = (c.work.clone(), c.edition.clone(), c.field);
        if by_key.insert(key, c).is_some() {
            return None;
        }
    }
    Some(by_key)
}

fn exchange(local: &[u8], incoming: &[u8], delta: bool) -> Option<String> {
    let a: Shelf = serde_json::from_slice(local).ok()?;
    let b: Shelf = serde_json::from_slice(incoming).ok()?;
    if a.version != 1 || b.version != 1 || a.profile != b.profile || !identifier(&a.profile) {
        return None;
    }
    let mut current = index(a.records)?;
    let changes = index(b.records)?;
    let mut changed = Vec::new();
    for (key, c) in changes {
        if let Some(existing) = current.get_mut(&key) {
            let prior = existing.clone();
            existing.merge(c)?;
            if delta && *existing != prior {
                changed.push(existing.clone())
            }
        } else {
            if delta {
                changed.push(c.clone())
            }
            current.insert(key, c);
        }
    }
    let records = if delta {
        changed
    } else {
        current.into_values().collect()
    };
    serde_json::to_string(&Shelf {
        version: 1,
        profile: a.profile,
        records,
    })
    .ok()
}

#[no_mangle]
pub unsafe extern "C" fn nh_exchange(
    local: *const u8,
    n: usize,
    incoming: *const u8,
    m: usize,
    delta: bool,
) -> *mut c_char {
    if n == 0 || m == 0 {
        return std::ptr::null_mut();
    }
    owned(exchange(
        std::slice::from_raw_parts(local, n),
        std::slice::from_raw_parts(incoming, m),
        delta,
    ))
}

// A delayed write may be retried after losing its acknowledgement. A different
// current page means another session advanced or deliberately reread the book.
#[no_mangle]
pub extern "C" fn nh_progress(
    current: u32,
    furthest: u32,
    base: u32,
    page: u32,
    total: u32,
) -> u32 {
    if page == 0 || page > total || (base != current && current != page) {
        return 0;
    }
    page.max(current.min(total)).max(furthest.min(total))
}

#[test]
fn exchange_contract_v1() {
    let windows = include_bytes!("../samples/exchange/windows-v1.json");
    let android = include_bytes!("../samples/exchange/android-v1.json");
    let merged = include_bytes!("../samples/exchange/merged-v1.json");
    let empty = include_bytes!("../samples/exchange/empty-delta-v1.json");
    let json = |bytes: &[u8]| serde_json::from_slice::<serde_json::Value>(bytes).unwrap();
    let (w, a) = (windows.as_slice(), android.as_slice());
    for (a, b) in [(w, a), (a, w)] {
        assert_eq!(
            json(exchange(a, b, false).unwrap().as_bytes()),
            json(merged)
        );
        let delta = exchange(merged, a, true).unwrap();
        assert_eq!(json(delta.as_bytes()), json(empty));
    }
}

#[cfg(test)]
mod reset_tests {
    use super::*;
    use serde_json::json;
    fn record(r: u64, page: u32) -> String {
        let pos = if page == 0 {
            Value::Null
        } else {
            json!({"page":page,"furthest":page,"total":100})
        };
        json!({"version":1,"profile":"fixture","records":[{"work":"site-42","edition":"pages-100","field":"reading","revision":r,"device":"test","value":pos,"extensions":{"appleFinished":false}}]}).to_string()
    }
    fn join(a: &str, b: &str) -> String {
        exchange(a.as_bytes(), b.as_bytes(), false).unwrap()
    }
    fn row(s: &str) -> Value {
        serde_json::from_str::<Value>(s).unwrap()["records"][0].clone()
    }
    #[test]
    fn reset_order_and_delta() {
        let events = [record(1, 90), record(2, 0), record(3, 5)];
        let [a, b, c] = &events;
        let want = join(&join(a, b), c);
        assert_eq!(
            row(&want)["value"],
            json!({"page":5,"furthest":5,"total":100})
        );
        assert_eq!(row(&want)["extensions"]["appleFinished"], false);
        for i in 0..3 {
            for j in 0..3 {
                if i == j {
                    continue;
                }
                let (x, y, z) = (&events[i], &events[j], &events[3 - i - j]);
                assert_eq!(join(&join(x, y), z), want);
                assert_eq!(join(x, &join(y, z)), want);
                assert_eq!(join(&want, x), want);
            }
        }
        assert_eq!(join(&want, &want), want);
        let before = join(a, c);
        assert_eq!(row(&before)["value"]["furthest"], 90);
        let delta = exchange(before.as_bytes(), b.as_bytes(), true).unwrap();
        assert_eq!(join(&before, &delta), want);
        assert!(row(&exchange(want.as_bytes(), a.as_bytes(), true).unwrap()).is_null());
    }
    #[test]
    fn reset_preserves_later_rereads() {
        let a = record(1, 90);
        let after = join(&record(3, 40), &record(4, 5));
        let both = join(&a, &after);
        let out = join(&both, &record(2, 0));
        assert_eq!(row(&out)["value"]["furthest"], 40);
        assert_eq!(row(&out)["value"]["page"], 5);
        assert_eq!(join(&out, &both), out);
        assert!(row(&join(&out, &record(4, 0)))["value"].is_null());
    }
}
