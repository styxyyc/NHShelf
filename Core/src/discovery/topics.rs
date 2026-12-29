use serde::Deserialize;
use std::collections::{HashMap, HashSet};

#[derive(Deserialize)]
pub(super) struct Topics {
    mode: u8,
    day: i64,
    round: usize,
    #[serde(default)]
    rows: Vec<Evidence>,
    rotation: Option<Rotation>,
}
#[derive(Deserialize)]
struct Evidence {
    id: String,
    source: String,
    weight: f64,
    tags: Vec<(u64, usize, u64)>,
}
struct Topic {
    id: u64,
    kind: usize,
    score: f64,
    books: HashSet<String>,
    liked: bool,
}
fn order(a: &Topic, b: &Topic) -> std::cmp::Ordering {
    b.score.total_cmp(&a.score).then(a.id.cmp(&b.id))
}
impl Topics {
    pub(super) fn select(self) -> Option<Vec<u64>> {
        if let Some(x) = self.rotation {
            return Some(x.select(self.mode, self.day.max(0) as usize, self.round));
        }
        if self.mode == 0 {
            return Some(vec![]);
        }
        let mut pool = HashMap::new();
        let mut favorites = 0;
        let mut votes = 0;
        for row in self.rows {
            let w = row.weight;
            let boost = match row.source.as_str() {
                "seed" if self.mode == 2 => 1.,
                _ if self.mode == 2 => continue,
                "favorite" => {
                    let f = 1. + 1.4 * (-(favorites as f64) / 21.).exp();
                    favorites += 1;
                    f
                }
                "reading" if w >= 0.5 => 0.5 * w,
                "vote" => {
                    votes += 1;
                    if votes > 12 || w <= 0.05 {
                        continue;
                    }
                    3. * w
                }
                _ => continue,
            };
            for (id, kind, count) in row.tags {
                if row.source == "reading" && !pool.contains_key(&id) {
                    continue;
                }
                let t = pool.entry(id).or_insert_with(|| Topic {
                    id,
                    kind,
                    score: 0.,
                    books: HashSet::new(),
                    liked: false,
                });
                let specificity = (1.5 - (count.max(1) as f64).log10() / 4.5).clamp(0.32, 1.25);
                t.score += boost * [1.15, 1.03, 1.05, 1., 0.68].get(kind)? * specificity;
                t.books.insert(row.id.clone());
                t.liked |= row.source == "vote" && w >= 0.4;
            }
        }
        let mut list: Vec<_> = pool.into_values().collect();
        if list.is_empty() {
            return Some(vec![]);
        }
        list.sort_by(order);
        let turn = (self.day + self.round as i64).max(0) as usize;
        let first = list.remove(if self.round == 0 {
            0
        } else {
            turn % list.len().min(4)
        });
        let mut result = vec![first.id];
        list.truncate(24);
        if !list.is_empty() {
            for t in &mut list {
                let overlap =
                    t.books.intersection(&first.books).count() as f64 / t.books.len() as f64;
                t.score *= (1. - 0.55 * overlap) * if t.kind == first.kind { 0.8 } else { 1. };
            }
            list.sort_by(order);
            let second = list
                .iter()
                .find(|t| !first.liked && t.liked)
                .unwrap_or(&list[turn % list.len().min(3)]);
            result.push(second.id);
        }
        Some(result)
    }
}

#[test]
fn topics_vote_and_reading() {
    let data = br#"{"op":"topics","mode":1,"day":0,"round":0,"rows":[
        {"source":"favorite","id":"a","weight":1,"tags":[[10,0,20],[20,1,20]]},
        {"source":"reading","id":"b","weight":1,"tags":[[30,0,5],[10,0,20]]},
        {"source":"vote","id":"c","weight":0.4,"tags":[[40,4,50000]]}]}"#;
    assert_eq!(super::calculate(data).as_deref(), Some("[10,40]"));
}
// Desktop rotates tag categories and reserves one slot for recent likes.
#[derive(Deserialize)]
struct Rotation {
    variety: bool,
    labels: Vec<Label>,
    boost: Vec<(u32, f64)>,
}
#[derive(Deserialize)]
struct Label {
    id: u64,
    kind: usize,
    owners: Vec<u32>,
}
impl Rotation {
    fn select(self, mode: u8, day: usize, round: usize) -> Vec<u64> {
        let boost: HashMap<_, _> = self.boost.into_iter().collect();
        let mut result = vec![];
        let mut represented = HashSet::<u32>::new();
        if mode == 1 {
            let mut interests: Vec<_> = boost.iter().filter(|(_, v)| **v >= 0.5).collect();
            interests.sort_by(|a, b| b.1.total_cmp(a.1).then(a.0.cmp(b.0)));
            interests.truncate(5);
            if !interests.is_empty() {
                let id = interests[round % interests.len()].0;
                let mut topics: Vec<_> = self
                    .labels
                    .iter()
                    .filter(|t| t.kind < 5 && t.owners.contains(id))
                    .collect();
                topics.sort_by_key(|t| ([3, 1, 2, 0, 4][t.kind], t.owners.len(), t.id));
                topics.truncate(10);
                if !topics.is_empty() {
                    let t = topics[round / interests.len() % topics.len()];
                    result.push(t.id);
                    represented.extend(&t.owners);
                }
            }
        }
        let step = round + if mode == 2 { 0 } else { day };
        let kinds = if mode == 2 {
            [1, 3, 2, 4, 0]
        } else {
            [3, 2, 0, 1, 4]
        };
        for kind in kinds.iter().cycle().skip(step % 5).take(5) {
            let mut options: Vec<_> = self
                .labels
                .iter()
                .filter(|t| t.kind == *kind && !result.contains(&t.id) && !t.owners.is_empty())
                .map(|t| {
                    let overlap = t
                        .owners
                        .iter()
                        .filter(|id| represented.contains(*id))
                        .count() as f64
                        / t.owners.len() as f64;
                    let interest: f64 = t.owners.iter().filter_map(|id| boost.get(id)).sum();
                    let support =
                        (1. + t.owners.len() as f64 + 3. * interest).ln() * (1. - 0.75 * overlap);
                    (t, support)
                })
                .collect();
            if options.is_empty() {
                continue;
            }
            options.sort_by(|a, b| b.1.total_cmp(&a.1).then(a.0.id.cmp(&b.0.id)));
            options.truncate(36);
            let width = options.len().min(if mode == 2 { 12 } else { 8 });
            let index = if mode != 2 && self.variety && options.len() > width && step % 5 == 2 {
                width + step / 5 % (options.len() - width)
            } else {
                (step / 5 + step % 5) % width
            };
            let t = options[index].0;
            result.push(t.id);
            represented.extend(&t.owners);
            if result.len() == 2 || mode == 0 {
                break;
            }
        }
        result
    }
}
