use serde::Deserialize;
use unicode_normalization::UnicodeNormalization;

#[derive(Deserialize)]
pub(super) struct Smart {
    items: Vec<Item>,
    rule: Rule,
}

#[derive(Deserialize)]
struct Item {
    id: String,
    title: String,
    author: String,
    language: String,
    pages: i32,
    current: i32,
    furthest: i32,
    finished: bool,
    multi: bool,
}

#[derive(Default, Deserialize, PartialEq)]
#[serde(rename_all = "lowercase")]
enum State {
    #[default]
    All,
    Unread,
    Reading,
    Finished,
}

#[derive(Default, Deserialize)]
#[serde(default, rename_all = "camelCase")]
struct Rule {
    state: State,
    query: String,
    language: String,
    min_pages: i32,
    multi_only: bool,
}

// Keep punctuation and spaces meaningful for a literal title or author substring.
fn folded(text: &str) -> String {
    text.nfkc().flat_map(char::to_lowercase).collect()
}

impl Smart {
    pub(super) fn filter(self) -> Vec<String> {
        let rule = self.rule;
        let query = folded(rule.query.trim());
        let language = rule.language.trim();
        self.items
            .into_iter()
            .filter(|book| {
                let state = if book.finished {
                    State::Finished
                } else if book.current > 0 || book.furthest > 0 {
                    State::Reading
                } else {
                    State::Unread
                };
                (rule.state == State::All || rule.state == state)
                    && (!rule.multi_only || book.multi)
                    && book.pages >= rule.min_pages.max(0)
                    && (language.is_empty() || book.language.eq_ignore_ascii_case(language))
                    && (query.is_empty()
                        || folded(&book.title).contains(&query)
                        || folded(&book.author).contains(&query))
            })
            .map(|book| book.id)
            .collect()
    }
}

#[cfg(test)]
mod tests {
    use super::super::calculate;
    use serde_json::{json, Value};

    fn run(rule: Value) -> Option<String> {
        let item = |id: &str, current: i32, furthest: i32, finished: bool, multi: bool| {
            json!({"id":id,"title":"Moon #1","author":"青森","language":"ja","pages":12,
                   "current":current,"furthest":furthest,"finished":finished,"multi":multi})
        };
        let request = json!({"op":"smart","rule":rule,"items":[
            item("z",0,0,false,true),item("b",2,5,false,false),
            item("a",0,3,false,true),item("完",0,0,true,true)
        ]});
        calculate(&serde_json::to_vec(&request).unwrap())
    }

    #[test]
    fn smart_states_and_order() {
        assert_eq!(run(json!({})).unwrap(), r#"["z","b","a","完"]"#);
        assert_eq!(run(json!({"state":"unread"})).unwrap(), r#"["z"]"#);
        assert_eq!(run(json!({"state":"reading"})).unwrap(), r#"["b","a"]"#);
        assert_eq!(run(json!({"state":"finished"})).unwrap(), r#"["完"]"#);
        assert!(run(json!({"state":"unknown"})).is_none());
    }

    #[test]
    fn smart_conditions_are_conjunctive() {
        let rule = json!({"state":"reading","query":" 森 ","language":"JA","minPages":12,"multiOnly":true});
        assert_eq!(run(rule).unwrap(), r#"["a"]"#);
        for rule in [json!({"minPages":13}), json!({"language":"zh"}), json!({"query":"moon 1"})] {
            assert_eq!(run(rule).unwrap(), "[]");
        }
        assert_eq!(run(json!({"query":"ＭＯＯＮ #1"})), run(json!({})));
    }
}
