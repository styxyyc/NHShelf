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

impl Change {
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
        if let (Data::Position(here), Data::Position(there)) = (&mut self.value, &other.value) {
            if here.total != there.total {
                return None;
            }
            here.furthest = here.furthest.max(there.furthest);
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
    for c in records {
        if !c.valid() {
            return None;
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
