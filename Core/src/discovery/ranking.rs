use super::*;
pub(super) type Counts = [Map; 5];
#[derive(Default, Deserialize)]
#[serde(default)]
struct Evidence {
    id: String,
    terms: Traits,
    pages: usize,
    weight: f64,
    days: f64,
    coverage: Option<f64>,
    explicit: bool,
}

#[derive(Default, Deserialize)]
#[serde(default)]
pub(super) struct Ranking {
    #[serde(flatten)]
    batch: Batch,
    favorites: Vec<Evidence>,
    reading: Vec<Evidence>,
    votes: Vec<Evidence>,
    prefix: Vec<Traits>,
    day: i64,
    round: i64,
    origin: String,
    limit: usize,
    variety: Option<f64>,
    local: bool,
    private: bool,
    frequency: Map,
    desktop: Option<desktop::Desktop>,
}
#[derive(Default)]
struct Taste {
    weights: Counts,
    reduced: Counts,
    support: Map,
    recent: Map,
    preference: Map,
    mass: f64,
    fresh: f64,
    lengths: [f64; 4],
    creators: HashSet<String>,
    revisit: f64,
}
fn band(n: usize) -> usize {
    match n {
        0..=12 => 0,
        13..=32 => 1,
        33..=64 => 2,
        _ => 3,
    }
}
fn add(map: &mut Map, key: &str, n: f64) {
    *map.entry(key.to_owned()).or_default() += n;
}
pub(super) fn value(map: &Map, key: &str) -> f64 {
    map.get(key).copied().unwrap_or_default()
}
pub(super) fn top(map: &Map, terms: &BTreeSet<String>) -> f64 {
    terms.iter().map(|t| value(map, t)).fold(0., f64::max)
}
impl Taste {
    fn learn(&mut self, v: &Traits, w: f64, recent: f64) {
        if w <= 0. {
            return;
        }
        for (i, terms) in v.iter().enumerate() {
            let part = w / (terms.len().max(1) as f64).sqrt();
            for t in terms {
                add(&mut self.weights[i], t, part);
            }
        }
        if !v[0].is_empty() {
            self.mass += w;
            self.fresh += recent;
            for t in &v[0] {
                add(&mut self.support, t, w);
                add(&mut self.recent, t, recent);
            }
        }
    }
    fn from(r: &mut Ranking, desktop: bool) -> Self {
        let mut p = Self::default();
        let b = &mut r.batch;
        let mut seen = HashSet::new();
        let mut authors = HashMap::new();
        let mut previous = BTreeSet::new();
        let mut runs = 0;
        let mut quota = Map::new();
        let stride = (r.favorites.len().saturating_sub(24) / 12).max(1);
        for f in &r.favorites {
            let i = seen.len();
            if !seen.insert(&f.id) {
                continue;
            }
            let names = &f.terms[3];
            let changed = !names.is_empty() && names.is_disjoint(&previous);
            if changed {
                runs += 1;
                if names
                    .iter()
                    .any(|t| runs - authors.get(t).copied().unwrap_or(runs) >= 3)
                {
                    p.revisit += 1.;
                }
                for t in names {
                    authors.insert(t, runs);
                }
                previous = names.clone();
            }
            p.creators.extend(names.iter().cloned());
            let w = (1. + 0.5 * (-(i as f64) / 45.).exp())
                * if desktop || changed || names.is_empty() {
                    1.
                } else {
                    0.6
                };
            p.learn(&f.terms, w, w * (-(i as f64) / 17.).exp());
            if b.anchors.len() < 24 && top(&quota, names) < 8. {
                b.anchors.push(f.terms.clone());
                for t in names {
                    add(&mut quota, t, 1.);
                }
            }
            if i >= 24 && (i - 24) % stride == 0 && b.history.len() < 12 {
                b.history.push(f.terms.clone());
            }
            if f.pages > 0 {
                p.lengths[band(f.pages)] += w;
            }
        }
        p.revisit /= runs.max(1) as f64;
        b.certainty = p.mass / (p.mass + 11.);
        if !r.private {
            for e in r.reading.iter().take(40) {
                let w = if let Some(x) = e.coverage {
                    if x < 0.25 || (!desktop && e.pages < 2) {
                        continue;
                    }
                    x.min(1.)
                } else {
                    e.weight
                };
                let w = w
                    * 0.5f64.powf(e.days.max(0.) / 14.)
                    * if !desktop && seen.contains(&e.id) {
                        0.4
                    } else {
                        1.
                    };
                p.learn(&e.terms, 0.65 * w, 0.45 * w);
                if w > 0.1 {
                    b.feedback.push(Signal {
                        terms: e.terms.clone(),
                        points: 5.5 * w,
                    });
                }
            }
            for e in r.votes.iter().take(80) {
                let w = e.weight * 0.5f64.powf(e.days.max(0.) / 30.);
                if e.explicit && w < 0. {
                    for (m, terms) in p.reduced.iter_mut().zip(&e.terms) {
                        for t in terms {
                            let n = value(m, t).min(w * 38.);
                            m.insert(t.clone(), n);
                        }
                    }
                    continue;
                }
                if w > 0. {
                    let boost = if !desktop && seen.contains(&e.id) {
                        1.5
                    } else {
                        3.
                    };
                    p.learn(&e.terms, w * boost, w * boost);
                }
                b.feedback.push(Signal {
                    terms: e.terms.clone(),
                    points: w * if w > 0. { 30. } else { 38. },
                });
            }
        }
        for m in &mut p.weights {
            let max = m.values().copied().fold(0., f64::max).ln_1p();
            for v in m.values_mut() {
                *v = v.ln_1p() / max;
            }
        }
        if desktop {
            return p;
        }
        for (t, n) in &p.support {
            let freq = r.frequency.get(t).copied().unwrap_or(0.01).max(0.002);
            let long = (n + 3. * freq) / (p.mass + 3.);
            let now = (value(&p.recent, t) + 3. * freq) / (p.fresh + 3.);
            let lift = ((0.67 * long + 0.33 * now) / freq).ln().max(0.);
            let reliable = (lift / 1.9).min(1.) * (0.35 + 0.65 * n / (n + 2.));
            let history = value(&p.weights[0], t) * (b.weight(t) / 1.55).min(1.);
            let prior = (n / p.mass.max(1.)).sqrt().min(1.) * (6. * freq.sqrt()).min(1.);
            p.preference.insert(
                t.clone(),
                ((0.7 * reliable + 0.3 * history) * b.certainty + prior * (1. - b.certainty))
                    * ((1. - freq) * 1.6).min(1.),
            );
            p.recent
                .insert(t.clone(), ((now - long) * 3.).clamp(0., 1.));
        }
        p
    }
    fn fit(&self, c: &mut Candidate) {
        for i in 0..5 {
            let tags = &c.terms[i];
            for t in tags {
                c.reduced = c.reduced.min(value(&self.reduced[i], t));
            }
            c.personal[i] = if i == 0 {
                let mut fits: Vec<_> = tags
                    .iter()
                    .map(|t| value(&self.preference, t) + 0.14 * value(&self.recent, t))
                    .collect();
                fits.sort_by(|a, b| b.total_cmp(a));
                (fits.iter().take(4).sum::<f64>() / (tags.len() as f64).sqrt().clamp(2., 3.6))
                    .min(1.)
            } else {
                top(&self.weights[i], tags)
            };
        }
    }
}
#[derive(Serialize)]
pub(super) struct Pick {
    pub(super) index: usize,
    pub(super) value: f64,
    #[serde(skip_serializing_if = "Option::is_none")]
    pub(super) revisit: Option<bool>,
    #[serde(skip_serializing_if = "Option::is_none")]
    pub(super) fresh: Option<bool>,
    pub(super) novelty: f64,
    pub(super) labels: [Option<String>; 5],
    #[serde(flatten)]
    pub(super) evidence: Score,
}
fn noise(day: i64, mode: usize, round: i64, seed: &str, id: &str) -> f64 {
    let name = ["daily", "favorites", "similar"][mode];
    let mut h = 14695981039346656037u64;
    for byte in format!("{day}|{name}|{round}|{seed}|{id}").bytes() {
        h = (h ^ byte as u64).wrapping_mul(1099511628211);
    }
    h = (h ^ (h >> 30)).wrapping_mul(0xbf58476d1ce4e5b9);
    ((h ^ (h >> 27)) % 10007) as f64 / 10007. - 0.5
}
impl Ranking {
    pub(super) fn profile(mut self) -> Option<String> {
        let p = Taste::from(&mut self, true);
        serde_json::to_string(
            &serde_json::json!({"weights":p.weights,"feedback":self.batch.feedback}),
        )
        .ok()
    }
    pub(super) fn rank(mut self) -> Option<Vec<Pick>> {
        let d = self.variety.unwrap_or(20.).clamp(0., 50.) / 100.;
        if let Some(desktop) = &self.desktop {
            return self.rerank(desktop.prepare(&self.batch)?, Taste::default(), d);
        }
        let b = &mut self.batch;
        if self.frequency.is_empty() {
            let mut authors = Map::new();
            for r in &b.rows {
                for t in &r.terms[3] {
                    add(&mut authors, t, 1.);
                }
            }
            let mut mass = 0.;
            for r in &b.rows {
                let w = (5. / top(&authors, &r.terms[3]).max(1.)).min(1.);
                mass += w;
                for t in &r.terms[0] {
                    add(&mut self.frequency, t, w);
                }
            }
            for x in self.frequency.values_mut() {
                *x = (*x + 0.5) / (mass + 1.);
            }
        }
        b.background();
        let p = Taste::from(&mut self, false);
        let b = &mut self.batch;
        let mode = b.mode;
        let c = b.certainty;

        for row in &mut b.rows {
            p.fit(row);
        }
        let scores = b.scores()?;
        let maximum = p.lengths.iter().copied().fold(0., f64::max);
        let mut seen = HashSet::new();
        let mut rows = Vec::new();
        for (i, mut evidence) in scores.into_iter().enumerate() {
            let row = &b.rows[i];
            if row.id == self.origin || !seen.insert(&row.id) {
                continue;
            }
            let v = &row.terms;
            let mut novelty = 0.;
            if mode == 1 {
                if !p.creators.is_empty() && !v[3].is_empty() {
                    if v[3].iter().any(|x| p.creators.contains(x)) {
                        evidence.score += 7. * p.revisit * (row.personal[0] + 0.2).min(1.);
                    } else {
                        novelty = (row.personal[0] * 1.5).min(1.) * (1. - p.revisit);
                        evidence.score += novelty * (3. + 12. * d);
                    }
                }
                if row.pages > 0 && maximum > 0. {
                    evidence.score += 2.5 * c * p.lengths[band(row.pages)] / maximum;
                }
            }
            let labels = std::array::from_fn(|k| {
                v[k].iter()
                    .filter(|t| {
                        !t.starts_with('\u{1f}')
                            && if evidence.direct[k] > 0. {
                                b.seed.as_ref().is_some_and(|s| s[k].contains(*t))
                            } else {
                                p.weights[k].contains_key(*t)
                            }
                    })
                    .min_by(|a, z| b.weight(z).total_cmp(&b.weight(a)))
                    .cloned()
            });
            rows.push(Pick {
                index: i,
                value: 0.,
                revisit: None,
                fresh: None,
                novelty,
                labels,
                evidence,
            });
        }
        if self.local && rows.len() > 420 {
            rows.sort_by(|a, z| z.evidence.score.total_cmp(&a.evidence.score));
            rows.truncate(420);
        }
        self.rerank(rows, p, d)
    }
    fn rerank(&self, rows: Vec<Pick>, p: Taste, d: f64) -> Option<Vec<Pick>> {
        let b = &self.batch;
        let mode = b.mode;
        let c = b.certainty;
        let pressure = if mode == 1 { c } else { 0. };
        let strength = (0.64 + 1.8 * d)
            * match mode {
                2 => 0.26,
                1 => 0.18 + 0.94 * c,
                _ => 1.,
            };
        let jitter: Vec<_> = b
            .rows
            .iter()
            .map(|r| noise(self.day, mode, self.round, &self.origin, &r.id))
            .collect();
        let vectors: Vec<_> = b.rows.iter().map(|r| b.vector(&r.terms)).collect();
        let mut closest = vec![0f64; b.rows.len()];
        let mut counts = Counts::default();
        let mut last = BTreeSet::new();
        let track =
            |v: &Traits, counts: &mut Counts, last: &mut BTreeSet<String>, closest: &mut [f64]| {
                *last = v[3].clone();
                for (i, terms) in v.iter().enumerate() {
                    for t in terms {
                        add(&mut counts[i], t, 1.);
                    }
                }
                let reference = b.vector(v);
                for row in &rows {
                    let i = row.index;
                    closest[i] = closest[i].max(b.similarity(&vectors[i], &reference).0);
                }
            };
        for v in &self.prefix {
            track(v, &mut counts, &mut last, &mut closest);
        }
        let mut returns = self.desktop.as_ref().map_or(0., |x| {
            self.prefix.iter().filter(|v| x.known(v)).count() as f64
        });
        let mut chosen = Vec::new();
        let mut blocked = HashSet::new();
        while !rows.is_empty() && chosen.len() < self.limit {
            let first = chosen.is_empty() && self.prefix.is_empty();
            let mut high = f64::NEG_INFINITY;
            let mut winner = None;
            let mut flags = None;
            for (j, r) in rows.iter().enumerate() {
                let i = r.index;
                if blocked.contains(&i) {
                    continue;
                }
                let v = &b.rows[i].terms;
                if let Some(x) = &self.desktop {
                    let (total, revisit, fresh) = x.quality(
                        b,
                        i,
                        &counts,
                        &last,
                        closest[i],
                        (self.prefix.len() + chosen.len()) as f64,
                        returns,
                        d,
                    );
                    if total > high {
                        high = total;
                        winner = Some(j);
                        flags = Some((revisit, fresh));
                    }
                    continue;
                }
                let mut total = r.evidence.score
                    + jitter[i] * d * if first { 3. } else { 10. }
                    + 8. * r.novelty * d;
                if !first {
                    let a = top(&counts[3], &v[3]);
                    if !v[3].is_disjoint(&last) {
                        total -= if mode == 2 { 16. } else { 24. };
                    }
                    let repeat = a * 5. + (a - 1.).max(0.) * 5. + (a - 2.).max(0.) * 27.;
                    let combined = (top(&counts[4], &v[4]) * 2.).min(10.)
                        + (top(&counts[2], &v[2]) * 2.).min(8.);
                    let (mut coverage, mut concentration, mut excess) = (0., 0., 0.);
                    for t in &v[0] {
                        let pref = value(&p.preference, t);
                        let used = value(&counts[0], t);
                        if used == 0. {
                            coverage += pref;
                        }
                        concentration += (pref * 2.).min(1.) * (used / 4.).min(1.);
                        excess += (pref * 2.).min(1.) * (used - 3.).max(0.);
                    }
                    let cost = closest[i] * (8. + 23. * d)
                        + (concentration * d * (4. + 12. * pressure)).min(18.);
                    let bonus = (coverage * (1.5 + 6. * d + 2. * pressure)).min(10.)
                        + if a == 0. && !v[3].is_empty() { 2. } else { 0. };
                    total -= strength
                        * (repeat + combined + cost + (excess * d * 10.).min(25.) * pressure
                            - bonus);
                }
                if total > high {
                    high = total;
                    winner = Some(j);
                }
            }
            let Some(j) = winner else { break };
            let i = rows[j].index;

            blocked.insert(i);
            blocked.extend(b.rows[i].duplicates.iter().copied());
            track(&b.rows[i].terms, &mut counts, &mut last, &mut closest);
            if self
                .desktop
                .as_ref()
                .is_some_and(|x| x.known(&b.rows[i].terms))
            {
                returns += 1.
            }
            chosen.push((j, high, flags));
        }
        let mut results: Vec<_> = rows.into_iter().map(Some).collect();
        Some(
            chosen
                .into_iter()
                .map(|(j, high, flags)| {
                    let mut r = results[j].take().unwrap();
                    if let Some((revisit, fresh)) = flags {
                        r.revisit = Some(revisit);
                        r.fresh = Some(fresh);
                    }
                    r.value = high;
                    r
                })
                .collect(),
        )
    }
}
#[cfg(test)]
mod tests {
    use super::*;
    use serde_json::{json, Value};
    #[test]
    fn apple_parity() {
        let book = |id, topic: &str, artist: &str| json!({"id":format!("site-{id}"),"terms":[[topic,"sky"],[],[],[artist],[]],"pages":if id==5{80}else{24},"likes":id*7});
        let seed = book(1, "rain", "A");
        let mut rows = vec![
            book(2, "rain", "A"),
            book(3, "rain", "A"),
            book(4, "rain", "B"),
            book(5, "sun", "A"),
            book(6, "sun", "C"),
            book(7, "snow", "D"),
        ];
        for (r, ranks) in rows.iter_mut().zip([
            [1, 2, 0],
            [2, 0, 0],
            [0, 1, 0],
            [0, 0, 2],
            [0, 0, 0],
            [3, 0, 0],
        ]) {
            r["ranks"] = json!(ranks);
        }
        rows[4]["related"] = json!(true);
        let mut input = json!({"op":"rank","day":123,"limit":6,"rows":rows});
        // ID and rounded score pairs from iOS/Tests/DiscoveryParity.json.
        let expected: Value =
            serde_json::from_str(include_str!("../../samples/apple-ranking.json")).unwrap();
        for (name, mode) in [
            ("cold", 0),
            ("similar", 2),
            ("favorite", 1),
            ("diverse", 1),
            ("skip", 1),
            ("like", 1),
            ("less", 1),
        ] {
            input["mode"] = json!(mode);
            if mode == 2 {
                input["seed"] = seed["terms"].clone();
                input["origin"] = seed["id"].clone();
            }
            if mode == 1 {
                input["seed"] = Value::Null;
                input["origin"] = json!("");
                input["favorites"] = json!([seed]);
            }
            if name == "diverse" {
                input["variety"] = json!(50);
            }
            if matches!(name, "skip" | "like" | "less") {
                let mut vote = if name == "less" {
                    seed.clone()
                } else {
                    rows[4].clone()
                };
                vote["weight"] = json!(if name == "like" { 1 } else { -1 });
                vote["explicit"] = json!(name == "less");
                input["votes"] = json!([vote]);
            }
            let out = calculate(&serde_json::to_vec(&input).unwrap()).unwrap();
            let picks: Vec<Value> = serde_json::from_str(&out).unwrap();
            assert_eq!(picks.len(), 6);
            let result: Vec<_> = picks
                .iter()
                .map(|r| {
                    (
                        r["index"].as_u64().unwrap() + 2,
                        (r["value"].as_f64().unwrap() * 1e6).round() as i64,
                    )
                })
                .collect();
            assert_eq!(json!(result), expected[name], "{name}");
        }
        input["private"] = json!(true);
        let private = calculate(&serde_json::to_vec(&input).unwrap());
        input["votes"] = json!([]);
        assert_eq!(private, calculate(&serde_json::to_vec(&input).unwrap()));
    }
}
