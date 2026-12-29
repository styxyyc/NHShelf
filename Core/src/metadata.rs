use super::*;
use std::path::Path;
use unicode_normalization::UnicodeNormalization;

const FIELDS: [&str; 10] = [
    "Title",
    "Series",
    "Number",
    "Writer",
    "Penciller",
    "LanguageISO",
    "Tags",
    "Genre",
    "PageCount",
    "Web",
];

#[derive(Default)]
pub(super) struct Metadata {
    pub fields: [String; FIELDS.len()],
    file: String,
}

impl Metadata {
    pub fn load(zip: &mut ZipArchive<File>, path: &str, index: Option<usize>) -> Self {
        let mut info = Self::default();
        info.file = Path::new(path)
            .file_stem()
            .unwrap_or_default()
            .to_string_lossy()
            .into_owned();
        let Some(index) = index else { return info };
        let Ok(entry) = zip.by_index(index) else {
            return info;
        };
        let size = entry.size();
        if !(1..=262144).contains(&size) {
            return info;
        }
        let mut xml = String::new();
        if entry.take(size + 1).read_to_string(&mut xml).ok() == Some(size as usize) {
            info.parse(&xml);
        }
        info
    }

    fn parse(&mut self, xml: &str) -> bool {
        // roxmltree rejects DTDs by default. Only direct scalar children are metadata.
        let Ok(doc) = roxmltree::Document::parse(xml) else {
            return false;
        };
        let root = doc.root_element();
        if root.tag_name().name() != "ComicInfo" {
            return false;
        }
        for (slot, key) in self.fields.iter_mut().zip(FIELDS) {
            let Some(node) = root
                .children()
                .find(|n| n.is_element() && n.tag_name().name().eq_ignore_ascii_case(key))
            else {
                continue;
            };
            if node.children().any(|n| n.is_element()) {
                continue;
            }
            let text: String = node
                .children()
                .filter(|n| n.is_text())
                .filter_map(|n| n.text())
                .collect();
            if text.encode_utf16().count() <= if key == "Tags" { 3500 } else { 512 } {
                *slot = text.split_whitespace().collect::<Vec<_>>().join(" ");
            }
        }
        true
    }

    fn matches(&self, query: &str, language: &str) -> bool {
        let primary = self.fields[5].split(['-', '_']).next().unwrap_or("");
        if !language.is_empty() && !primary.eq_ignore_ascii_case(language) {
            return false;
        }
        if query.trim().is_empty() {
            return true;
        }
        let haystack = self.fields[..8]
            .iter()
            .chain([&self.file])
            .map(|s| normalized(s))
            .collect::<Vec<_>>();
        query
            .split_whitespace()
            .map(normalized)
            .all(|word| !word.is_empty() && haystack.iter().any(|s| s.contains(&word)))
    }
}

fn normalized(value: &str) -> String {
    value
        .nfkc()
        .filter(|c| c.is_alphanumeric())
        .flat_map(char::to_lowercase)
        .collect()
}

#[no_mangle]
pub unsafe extern "C" fn nh_comic_info(data: *const u8, len: usize) -> *mut c_char {
    if !(1..=262144).contains(&len) {
        return ptr::null_mut();
    }
    let Ok(xml) = std::str::from_utf8(std::slice::from_raw_parts(data, len)) else {
        return ptr::null_mut();
    };
    let mut info = Metadata::default();
    if !info.parse(xml) {
        return ptr::null_mut();
    }
    let map = FIELDS
        .into_iter()
        .zip(info.fields)
        .collect::<std::collections::BTreeMap<_, _>>();
    crate::catalog::owned(serde_json::to_string(&map).ok())
}

#[no_mangle]
pub unsafe extern "C" fn nh_field(book: &Book, field: u32, len: *mut usize) -> *const u8 {
    let Some(value) = book.info.fields.get(field as usize) else {
        *len = 0;
        return ptr::null();
    };
    *len = value.len();
    value.as_ptr()
}

#[no_mangle]
pub unsafe extern "C" fn nh_matches(
    book: &Book,
    query: *const c_char,
    language: *const c_char,
) -> bool {
    let (Ok(q), Ok(lang)) = (
        CStr::from_ptr(query).to_str(),
        CStr::from_ptr(language).to_str(),
    ) else {
        return false;
    };
    book.info.matches(q, lang)
}

#[no_mangle]
pub extern "C" fn nh_cover(book: &Book, saved_page: usize) -> usize {
    if (1..=book.pages.len()).contains(&saved_page) {
        saved_page - 1
    } else {
        0
    }
}
