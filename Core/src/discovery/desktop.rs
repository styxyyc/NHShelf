use super::ranking::{top, value, Counts, Pick};
use super::*;
#[derive(Deserialize)]
pub(super) struct Desktop {
    profile: Counts,
    expected: Map,
    familiar: HashSet<String>,
    breadth: f64,
    rate: f64,
    trust: f64,
    dual: bool,
    entries: Vec<Entry>,
}
#[derive(Deserialize)]
struct Entry {
    score: f64,
    memory: f64,
    jitter: f64,
    interests: Map,
}
impl Desktop {
    pub(super) fn prepare(&self, b: &Batch) -> Option<Vec<Pick>> {
        if b.mode>2 || self.entries.len() != b.rows.len() {
            return None;
        }
        Some(
            self.entries
                .iter()
                .enumerate()
                .map(|(index, x)| Pick {
                    index,
                    revisit: None,
                    fresh: None,
                    value: 0.,
                    novelty: 0.,
                    labels: Default::default(),
                    evidence: Score {
                        score: x.score,
                        ..Default::default()
                    },
                })
                .collect(),
        )
    }
    pub(super) fn known(&self, v: &Traits) -> bool {
        v[3].iter().any(|t| self.familiar.contains(t))
    }
    pub(super) fn quality(
        &self,
        b: &Batch,
        i: usize,
        used: &Counts,
        last: &BTreeSet<String>,
        closest: f64,
        n: f64,
        returns: f64,
        d: f64,
    ) -> (f64, bool, bool) {
        let mode = b.mode;
        let row = &b.rows[i];
        let v = &row.terms;
        let x = &self.entries[i];
        let share = (0.39 + 0.25 * self.breadth + 0.60 * self.rate - 0.46 * d).clamp(0.25, 0.94);
        let slot = |p: f64, k: f64| (n * p + k).floor() < ((n + 1.) * p + k).floor();
        let revisit = self.dual && slot(share, 0.15);
        let explore = n > 0. && slot(d, 0.45);
        let rank = if revisit { x.memory } else { x.score };
        if n == 0. {
            return (rank + x.jitter * d * 8., revisit, false);
        }
        let a = top(&used[3], &v[3]);
        let g = top(&used[4], &v[4]);
        let s = top(&used[2], &v[2]);
        let same = !v[3].is_disjoint(last);
        let fresh = if v[3].is_empty() {
            !v[4].is_empty() && g == 0.
        } else {
            a == 0.
        };
        let mut penalty = if self.dual && !revisit {
            let repeat = if a <= 1. {
                a * 2.
            } else {
                2. + ((a - 1.) * 13.).min(37.)
            };
            repeat
                + (g * 1.3).min(8.)
                + (s * 1.1).min(5.)
                + closest * if explore { 19. } else { 10. } * (0.27 + d * 1.4).min(1.)
                + if same { 22. } else { 0. }
        } else {
            (a * 7. + (a - 1.).max(0.) * 5.).min(36.)
                + (g * 2.).min(10.)
                + (s * 1.8).min(8.)
                + closest * if explore { 23. } else { 12. }
                + if same { 17. } else { 0. }
        };
        if !revisit && mode != 2 {
            let sum: f64 = v[0]
                .iter()
                .map(|t| {
                    (value(&used[0], t) - (value(&self.expected, t) * n).max(1.)).max(0.)
                        * b.weight(t).min(1.)
                })
                .sum();
            let mut cost = (7. * sum / v[0].len().max(4) as f64).min(17.);
            if mode == 1 && self.rate < 1. && self.known(v) {
                cost += ((returns - n * self.rate * (1. - d)) * 13.).clamp(0., 19.);
            }
            penalty += cost * if mode == 1 { 0.62 } else { 1. };
        }
        penalty += (a - 2.).max(0.) * if mode == 1 { 43. } else { 19. };
        let mut bonus = 0.;
        for (k, terms) in v.iter().enumerate() {
            let best = terms
                .iter()
                .map(|t| {
                    let mut p = value(&self.profile[k], t);
                    if mode == 2 {
                        p *= 0.12
                    }
                    if mode == 1 && !revisit && k > 0 {
                        p *= self.trust * 0.62
                    }
                    if b.seed.as_ref().is_some_and(|seed| seed[k].contains(t)) {
                        p = 1.
                    }
                    if k == 0 {
                        p *= b.weight(t).min(1.)
                    }
                    p / (1. + value(&used[k], t))
                })
                .fold(0., f64::max);
            bonus += best * [4., 2., 3., 3., 1.][k];
        }
        bonus *= if explore { 1.45 } else { 0.85 };
        let gap: f64 = x
            .interests
            .iter()
            .map(|(t, w)| {
                let seen = value(&used[0], t);
                w * (1. / (1. + seen) - (seen - (n * 0.35).max(1.5)).max(0.) * 0.26)
            })
            .sum();
        bonus += (gap * 3.5).clamp(-10., 10.);
        if fresh {
            bonus += if explore { 13. } else { 2. }
        }
        if mode == 2 {
            bonus *= 0.48
        }
        if mode == 1 && !revisit {
            bonus *= 0.34 + 0.22 * self.trust
        }
        if explore && mode == 0 && row.ranks[0] == 0 && (row.ranks[1] > 0 || row.ranks[2] > 0) {
            bonus += 5.
        }
        let scale = (0.64 + d * 1.8) * if mode == 2 { 0.72 } else { 1. };
        let noise = if explore { 10. } else { d * 26. } * if self.dual { 0.56 } else { 1. };
        (
            rank + (bonus - penalty) * scale + x.jitter * noise,
            revisit,
            explore && fresh,
        )
    }
}
