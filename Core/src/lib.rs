use std::{
    collections::HashSet,
    ffi::{c_char, CStr},
    fs::File,
    io::Read,
    ptr,
};
use zip::ZipArchive;

pub struct Book {
    zip: ZipArchive<File>,
    pages: Vec<(String, usize)>,
    buffer: Vec<u8>,
}

fn key(name: &str) -> String {
    let mut out = String::new();
    let mut rest = name;
    while let Some(start) = rest.find(|c: char| c.is_ascii_digit()) {
        out.push_str(&rest[..start]);
        rest = &rest[start..];
        let end = rest
            .find(|c: char| !c.is_ascii_digit())
            .unwrap_or(rest.len());
        out.push_str(&format!("{:0>15}", &rest[..end]));
        rest = &rest[end..];
    }
    out.push_str(rest);
    out.to_lowercase()
}

fn open(file: File) -> Option<Book> {
    let mut zip = ZipArchive::new(file).ok()?;
    if zip.len() > 21000 {
        return None;
    }
    let mut pages = Vec::new();
    let mut seen = HashSet::new();
    let mut total = 0;
    for i in 0..zip.len() {
        let entry = zip.by_index_raw(i).ok()?;
        let name = entry.name();
        let ext = std::path::Path::new(name)
            .extension()
            .and_then(|s| s.to_str())
            .unwrap_or("")
            .to_ascii_lowercase();
        if name.starts_with("__MACOSX/")
            || !matches!(
                ext.as_str(),
                "jpg" | "jpeg" | "png" | "webp" | "gif" | "avif"
            )
        {
            continue;
        }
        if !(16..=50331648).contains(&entry.size())
            || entry.encrypted()
            || name.len() > 512
            || name.contains("..")
            || name.contains(['\\', ':', '\0'])
            || name.starts_with('/')
            || !seen.insert(name.to_lowercase())
        {
            return None;
        }
        total += entry.size();
        if total > 4294967296 || pages.len() >= 20000 {
            return None;
        }
        pages.push((name.to_owned(), i));
    }
    pages.sort_by_cached_key(|p| key(&p.0));
    if pages.is_empty() {
        return None;
    }
    Some(Book {
        zip,
        pages,
        buffer: Vec::new(),
    })
}

#[no_mangle]
pub unsafe extern "C" fn nh_open(path: *const c_char, out: *mut *mut Book) -> i32 {
    *out = ptr::null_mut();
    let Ok(path) = CStr::from_ptr(path).to_str() else {
        return 1;
    };
    let Ok(file) = File::open(path) else { return 1 };
    let Some(book) = open(file) else { return 2 };
    *out = Box::into_raw(Box::new(book));
    0
}

#[no_mangle]
pub unsafe extern "C" fn nh_count(book: &Book) -> usize {
    book.pages.len()
}

#[no_mangle]
pub unsafe extern "C" fn nh_get(
    book: &mut Book,
    index: usize,
    name_only: bool,
    len: *mut usize,
) -> *const u8 {
    *len = 0;
    let Some((name, id)) = book.pages.get(index) else {
        return ptr::null();
    };
    if name_only {
        *len = name.len();
        return name.as_ptr();
    }
    let Ok(entry) = book.zip.by_index(*id) else {
        return ptr::null();
    };
    let size = entry.size();
    book.buffer.clear();
    if entry.take(size + 1).read_to_end(&mut book.buffer).is_err()
        || book.buffer.len() as u64 != size
    {
        return ptr::null();
    }
    *len = book.buffer.len();
    book.buffer.as_ptr()
}

#[no_mangle]
pub unsafe extern "C" fn nh_close(book: *mut Book) {
    drop(Box::from_raw(book))
}
