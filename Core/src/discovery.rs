mod desktop;
mod ranking;
mod smart;
mod topics;
use crate::catalog::owned;
use serde::{Deserialize, Serialize};
use std::{
    collections::{BTreeSet, HashMap, HashSet},
    ffi::c_char,
};

type Traits = [BTreeSet<String>; 5];
type Map = HashMap<String, f64>;
#[derive(Default, Deserialize)]
#[serde(default)]
struct Candidate {
    id: String,
    pages: usize,
    duplicates: Vec<usize>,
    terms: Traits,
    personal: [f64; 5],
    ranks: [u32; 3],
    likes: Option<u64>,
    related: bool,
    penalty: f64,
    language: f64,
    reduced: f64,
}
#[derive(Serialize, Deserialize)]
struct Signal {
    terms: Traits,
    points: f64,
}
#[derive(Default, Deserialize)]
#[serde(default)]
struct Batch {
    mode: usize,
    rows: Vec<Candidate>,
    seed: Option<Traits>,
    rarity: Map,
    feedback: Vec<Signal>,
    anchors: Vec<Traits>,
    history: Vec<Traits>,
    certainty: f64,
    similarity: Option<[f64; 5]>,
    weights: Option<[f64; 8]>,
    neutral: f64,
}
#[derive(Default, Serialize)]
struct Score {
    score: f64,
    direct: [f64; 5],
    points: [f64; 5],
    charts: [f64; 3],
    all: f64,
    positive: f64,
    negative: f64,
    connection: f64,
    overlap: usize,
}
const WEIGHTS: [[f64; 8]; 3] = [
    [16., 4., 5., 6., 4., 8., 36., 21.],
    [61., 5., 6., 8., 4., 6., 5., 5.],
    [58., 12., 11., 12., 4., 1., 1., 1.],
];
fn chart(rank: u32) -> f64 {
    if rank == 0 {
        0.
    } else {
        1. / (1. + (rank - 1) as f64 / 18.).sqrt()
    }
}
fn popularity(n: u64) -> f64 {
    ((n as f64).ln_1p() / 50001f64.ln()).min(1.)
}

struct Vector<'a> {
    terms: &'a Traits,
    mass: f64,
}
impl Batch {
    fn weight(&self, t: &str) -> f64 {
        *self.rarity.get(t).unwrap_or(&1.)
    }
    fn vector<'a>(&self, t: &'a Traits) -> Vector<'a> {
        Vector {
            terms: t,
            mass: t[0].iter().map(|x| self.weight(x)).sum(),
        }
    }
    fn compare(&self, a: &Vector, b: &Vector) -> ([f64; 5], f64, usize) {
        let mut matched = [0.; 5];
        let (mut common, mut evidence, mut count) = (0., 0., 0);
        for t in a.terms[0].intersection(&b.terms[0]) {
            let w = self.weight(t);
            common += w;
            evidence += (w - 0.60).max(0.);
            count += 1;
        }
        if common > 0. {
            matched[0] = common / (a.mass * b.mass).sqrt();
        }
        for i in 1..5 {
            if !a.terms[i].is_disjoint(&b.terms[i]) {
                matched[i] = 1.;
            }
        }
        (matched, ((evidence - 0.75) / 3.4).clamp(0., 1.), count)
    }
    fn similarity(&self, a: &Vector, b: &Vector) -> (f64, f64) {
        let (m, combo, _) = self.compare(a, b);
        let weights = self.similarity.unwrap_or([62., 9., 10., 14., 5.]);
        let mut sum = 0.;
        let mut denom = 0.;
        for i in 0..5 {
            if self.similarity.is_some() && a.terms[i].is_empty() && b.terms[i].is_empty() {
                continue;
            }
            sum += weights[i] * m[i];
            denom += weights[i];
        }
        (if denom > 0. { sum / denom } else { 0. }, combo)
    }
    fn background(&mut self) {
        if self.rarity.is_empty() {
            let mut docs = HashMap::new();
            for c in &self.rows {
                for t in &c.terms[0] {
                    *docs.entry(t).or_insert(0) += 1;
                }
            }
            for (t, n) in docs {
                let idf = 0.54 * ((self.rows.len() + 2) as f64 / (n + 1) as f64).ln() + 0.36;
                self.rarity.insert(
                    t.clone(),
                    idf.clamp(0.36, 1.75) * if t.starts_with('\u{1f}') { 0.55 } else { 1. },
                );
            }
        }
    }
    fn scores(&mut self) -> Option<Vec<Score>> {
        let w = self.weights.unwrap_or(*WEIGHTS.get(self.mode)?);
        self.background();
        let seed = self.seed.as_ref().map(|t| self.vector(t));
        let feedback: Vec<_> = self
            .feedback
            .iter()
            .map(|s| (self.vector(&s.terms), s.points))
            .collect();
        let anchors: Vec<_> = self
            .anchors
            .iter()
            .chain(&self.history)
            .map(|t| self.vector(t))
            .collect();
        Some(
            self.rows
                .iter()
                .map(|c| {
                    let v = self.vector(&c.terms);
                    let (mut direct, combo, overlap) = seed
                        .as_ref()
                        .map(|b| self.compare(&v, b))
                        .unwrap_or_default();
                    if self.similarity.is_none() {
                        direct[0] = 0.75 * direct[0] + 0.25 * combo;
                    }
                    let points = std::array::from_fn(|i| {
                        w[i] * if self.mode == 2 {
                            0.98 * direct[i] + 0.02 * c.personal[i]
                        } else {
                            c.personal[i]
                        }
                    });
                    let [today, week, total] = c.ranks.map(chart);
                    let charts = [today * w[6], week * w[7], total * w[5]];
                    let all = total.max(
                        0.8 * c.likes.map(popularity).unwrap_or(if total == 0. {
                            self.neutral
                        } else {
                            0.
                        }),
                    );
                    let mut score = points.iter().sum::<f64>()
                        + w[5] * all
                        + charts[0]
                        + charts[1]
                        + c.language
                        - c.penalty;
                    if self.mode == 0 {
                        score -= 0.65 * charts[0].min(charts[1]);
                    }
                    if self.mode == 2 && c.related {
                        score += 7.;
                    }
                    let mut positive: f64 = 0.;
                    let mut negative = c.reduced.min(0.);
                    for (other, strength) in &feedback {
                        let (mut affinity, _) = self.similarity(&v, other);
                        if other.terms[0].is_empty() && !v.terms[3].is_disjoint(&other.terms[3]) {
                            affinity = affinity.max(0.78);
                        }
                        positive = positive.max(affinity * strength);
                        negative = negative.min(affinity * strength);
                    }
                    score += (positive + negative) * if self.mode == 2 { 0.6 } else { 1. };
                    let mut best: f64 = 0.;
                    let mut recent: f64 = 0.;
                    if self.mode == 1 {
                        for (i, other) in anchors.iter().enumerate() {
                            let (s, combo) = self.similarity(&v, other);
                            let strength = s + 0.46 * combo;
                            if i < self.anchors.len() {
                                best = best.max(strength);
                                recent = recent.max(strength * (-(i as f64) / 18.).exp());
                            } else {
                                best = best.max(0.94 * strength);
                            }
                        }
                    }
                    let connection =
                        best * (50. - 33. * self.certainty) + recent * (5. + 6. * self.certainty);
                    Score {
                        score: score + connection,
                        direct,
                        points,
                        charts,
                        all,
                        positive,
                        negative,
                        connection,
                        overlap,
                    }
                })
                .collect(),
        )
    }
}

#[derive(Default, Deserialize)]
#[serde(default)]
struct Entry {
    id: String,
    title: String,
    tags: Vec<String>,
    languages: Vec<String>,
    hidden: bool,
}
#[derive(Default, Deserialize)]
#[serde(default)]
struct Page {
    rows: Vec<Entry>,
    seen: HashSet<String>,
    distinct: bool,
    offset: usize,
    language: String,
    include: Vec<String>,
    exclude: Vec<String>,
    ignored: Vec<String>,
}
fn select(mut p: Page) -> Vec<[usize; 2]> {
    let mut kept = Vec::new();
    for (i, r) in p.rows.iter().enumerate() {
        if r.hidden
            || (!p.language.is_empty() && !r.languages.contains(&p.language))
            || p.ignored
                .iter()
                .any(|q| !q.is_empty() && r.title.contains(q))
        {
            continue;
        }
        let has = |q: &String| {
            r.tags
                .iter()
                .any(|s| s == q || s.split_once(':').is_some_and(|(_, v)| v == q))
        };
        if !p.include.iter().all(has) || p.exclude.iter().any(has) {
            continue;
        }
        if p.distinct && !p.seen.insert(r.id.clone()) {
            continue;
        }
        kept.push([i, p.offset.saturating_add(i + 1)]);
    }
    kept
}
#[derive(Deserialize)]
struct Window {
    first: usize,
    last: usize,
    total: usize,
    #[serde(default)]
    reverse: bool,
    #[serde(default)]
    explore: bool,
    #[serde(default)]
    requested: HashSet<usize>,
}

fn plan(w: Window) -> Option<serde_json::Value> {
    if w.first > w.last || w.last >= w.total {
        return None;
    }
    let visible = w.last - w.first + 1;
    let ahead = if w.explore {
        4
    } else {
        (visible + visible / 2).clamp(6, 24)
    };
    let edge = if w.explore {
        (w.total / 2).clamp(3, 5)
    } else {
        ahead.max(10).min(w.total.saturating_mul(2) / 3)
    };
    let remaining = if w.reverse {
        w.first
    } else {
        w.total - 1 - w.last
    };
    let indices: Vec<_> = (1..=ahead.min(remaining))
        .map(|i| if w.reverse { w.first - i } else { w.last + i })
        .filter(|i| !w.requested.contains(i))
        .collect();
    Some(
        serde_json::json!({"indices":indices,"more":remaining<=edge && (!w.explore || !w.reverse)}),
    )
}

#[derive(Deserialize)]
#[serde(tag = "op", rename_all = "lowercase")]
enum Request {
    Smart(smart::Smart),
    Topics(topics::Topics),
    Score(Batch),
    Rank(ranking::Ranking),
    Profile(ranking::Ranking),
    Page(Page),
    Prefetch(Window),
}
fn calculate(bytes: &[u8]) -> Option<String> {
    match serde_json::from_slice(bytes).ok()? {
        Request::Smart(s) => serde_json::to_string(&s.filter()).ok(),
        Request::Topics(t) => serde_json::to_string(&t.select()?).ok(),
        Request::Profile(r) => r.profile(),
        Request::Rank(r) => serde_json::to_string(&r.rank()?).ok(),
        Request::Score(mut batch) => serde_json::to_string(&batch.scores()?).ok(),
        Request::Prefetch(w) => Some(plan(w)?.to_string()),
        Request::Page(page) => serde_json::to_string(&select(page)).ok(),
    }
}
#[no_mangle]
pub unsafe extern "C" fn nh_discovery(data: *const u8, len: usize) -> *mut c_char {
    if data.is_null() || len == 0 {
        return std::ptr::null_mut();
    }
    owned(calculate(std::slice::from_raw_parts(data, len)))
}
#[cfg(test)]
mod tests {
    use super::*;
    #[test]
    fn prefetch_window() {
        let query = |s: &str| {
            serde_json::from_str::<serde_json::Value>(&calculate(s.as_bytes()).unwrap()).unwrap()
        };
        let forward = query(r#"{"op":"prefetch","first":8,"last":15,"total":24,"requested":[17]}"#);
        assert_eq!(
            forward["indices"],
            serde_json::json!([16, 18, 19, 20, 21, 22, 23])
        );
        assert_eq!(forward["more"], true);
        let reverse = query(r#"{"op":"prefetch","first":3,"last":8,"total":24,"reverse":true}"#);
        assert_eq!(reverse["indices"], serde_json::json!([2, 1, 0]));
        let deck = query(r#"{"op":"prefetch","first":5,"last":5,"total":12,"explore":true}"#);
        assert_eq!(deck["indices"], serde_json::json!([6, 7, 8, 9]));
        assert_eq!(deck["more"], false);
    }
    #[test]
    fn discovery_feedback_and_ranks() {
        let result = calculate(include_bytes!("../samples/discovery.json")).unwrap();
        let scores: serde_json::Value = serde_json::from_str(&result).unwrap();
        assert!(scores[0]["positive"].as_f64().unwrap() >= 23.);
        assert!(scores[1]["negative"].as_f64().unwrap() < 0.);
        assert!(scores[0]["score"].as_f64() > scores[1]["score"].as_f64());
        assert!(
            scores[0]["connection"].as_f64().unwrap() > scores[1]["connection"].as_f64().unwrap()
        );
        let page=br#"{"op":"page","distinct":true,"offset":24,"seen":["a"],"exclude":["x"],"rows":[{"id":"a"},{"id":"b","tags":["tag:x"]},{"id":"c"},{"id":"c"}]}"#;
        assert_eq!(calculate(page).unwrap(), "[[2,27]]");
    }
}
