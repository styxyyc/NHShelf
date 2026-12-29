use serde_json::{json, Value};
use std::{
    collections::HashSet,
    ffi::{c_char, CStr, CString},
    ptr,
};

pub(crate) fn owned(text: Option<String>) -> *mut c_char {
    text.and_then(|s| CString::new(s).ok())
        .map_or(ptr::null_mut(), CString::into_raw)
}

#[no_mangle]
pub unsafe extern "C" fn nh_text_free(text: *mut c_char) {
    if !text.is_null() {
        drop(CString::from_raw(text))
    }
}

fn escape(term: &str) -> String {
    use std::fmt::Write;
    let mut s = String::new();
    for b in term.bytes() {
        if b.is_ascii_alphanumeric() || b"-._~".contains(&b) {
            s.push(b as char)
        } else {
            let _ = write!(s, "%{b:02X}");
        }
    }
    s
}

fn route(kind: &str, id: i32, page: i32, sort: &str, term: &str) -> Option<String> {
    if page <= 0 {
        return None;
    }
    let order = match sort {
        "popular-today" | "popular-week" | "popular-month" | "popular" => sort,
        _ => "date",
    };
    Some(match kind {
        "latest" => format!("galleries?page={page}&per_page=24"),
        "hot" => "galleries/popular".into(),
        "tag" if id > 0 => {
            format!("galleries/tagged?tag_id={id}&sort={order}&page={page}&per_page=24")
        }
        "related" if id > 0 => format!("galleries/{id}/related"),
        "search" if !term.is_empty() => {
            format!("search?query={}&sort={order}&page={page}", escape(term))
        }
        "favorites" => {
            let fav = match sort {
                "newest" | "oldest" | "popular" => sort,
                _ => "favorited",
            };
            let query = if term.is_empty() {
                String::new()
            } else {
                format!("&q={}", escape(term))
            };
            format!("favorites?sort={fav}&page={page}{query}")
        }
        _ => return None,
    })
}

#[no_mangle]
pub unsafe extern "C" fn nh_route(
    kind: *const c_char,
    id: i32,
    page: i32,
    sort: *const c_char,
    query: *const u8,
    len: usize,
) -> *mut c_char {
    owned((|| {
        route(
            CStr::from_ptr(kind).to_str().ok()?,
            id,
            page,
            CStr::from_ptr(sort).to_str().ok()?,
            if len == 0 {
                ""
            } else {
                std::str::from_utf8(std::slice::from_raw_parts(query, len)).ok()?
            },
        )
    })())
}

fn listing(bytes: &[u8], hot: bool) -> Option<String> {
    let mut doc: Value = serde_json::from_slice(bytes).ok()?;
    if hot {
        doc = json!({"result":doc});
    }
    let pages = match doc.get("num_pages") {
        Some(p) => i32::try_from(p.as_u64()?).ok()?,
        None => 1,
    };
    let rows = doc.get_mut("result")?.as_array_mut()?;
    if rows.len() > 1000 || (pages == 0 && !rows.is_empty()) {
        return None;
    }
    let mut seen = HashSet::new();
    let mut kept = Vec::new();
    for row in rows.drain(..) {
        let id = i32::try_from(row.get("id")?.as_u64()?).ok()?;
        if id == 0 {
            return None;
        }
        let hidden = match row.get("blacklisted") {
            Some(b) => b.as_bool()?,
            None => false,
        };
        if !hidden && seen.insert(id) {
            kept.push(row)
        }
    }
    *rows = kept;
    Some(doc.to_string())
}

#[no_mangle]
pub unsafe extern "C" fn nh_listing(data: *const u8, len: usize, hot: bool) -> *mut c_char {
    if len == 0 {
        return ptr::null_mut();
    }
    owned(listing(std::slice::from_raw_parts(data, len), hot))
}

#[no_mangle]
pub extern "C" fn nh_range_matches(
    offset: i64,
    total: i64,
    from: i64,
    to: i64,
    length: i64,
    body: i64,
) -> bool {
    offset > 0
        && offset < total
        && from == offset
        && to == total - 1
        && length == total
        && (body == -1 || body == total - offset)
}
