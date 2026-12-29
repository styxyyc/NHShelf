use std::{
    collections::HashSet,
    ffi::{c_char, CStr},
    fs::File,
    io::Read,
    ptr,
};
use zip::ZipArchive;
mod catalog;
mod discovery;
mod metadata;
mod raw;
mod shelf;

pub struct Book {
    info: metadata::Metadata,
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

fn open(file: File, path: &str) -> Option<Book> {
    let mut zip = ZipArchive::new(file).ok()?;
    if zip.len() > 21000 {
        return None;
    }
    let mut pages = Vec::new();
    let mut seen = HashSet::new();
    let mut total = 0;
    let mut info = None;
    let mut duplicate_info = false;
    for i in 0..zip.len() {
        let entry = zip.by_index_raw(i).ok()?;
        let name = entry.name();
        if name
            .rsplit('/')
            .next()
            .unwrap_or("")
            .eq_ignore_ascii_case("ComicInfo.xml")
            && !name
                .split('/')
                .next()
                .unwrap_or("")
                .eq_ignore_ascii_case("__MACOSX")
        {
            duplicate_info |= info.replace(i).is_some();
            continue;
        }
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
        info: metadata::Metadata::load(&mut zip, path, if duplicate_info { None } else { info }),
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
    let Some(book) = open(file, path) else {
        return 2;
    };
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
    book.buffer.clear();
    if !copy_page(&mut book.zip, *id, &mut book.buffer) {
        return ptr::null();
    }
    *len = book.buffer.len();
    book.buffer.as_ptr()
}

#[no_mangle]
pub unsafe extern "C" fn nh_close(book: *mut Book) {
    drop(Box::from_raw(book))
}

fn copy_page(zip: &mut ZipArchive<File>, id: usize, mut output: impl std::io::Write) -> bool {
    let Ok(entry) = zip.by_index(id) else {
        return false;
    };
    let size = entry.size();
    // Reach EOF for zip's CRC check, but never inflate past the declared size + 1.
    std::io::copy(&mut entry.take(size + 1), &mut output).ok() == Some(size)
}

#[no_mangle]
pub extern "C" fn nh_verify_page(book: &mut Book, index: usize) -> bool {
    let Some((_, id)) = book.pages.get(index) else {
        return false;
    };
    copy_page(&mut book.zip, *id, std::io::sink())
}

// The desktop reader caches a validated directory, never an open file. Read
// the named member into the caller's pinned buffer in cancellable chunks.
#[no_mangle]
pub unsafe extern "C" fn nh_read_member(
    path: *const c_char,
    name: *const c_char,
    crc: u32,
    dest: *mut u8,
    len: usize,
    cancelled: extern "C" fn() -> i32,
) -> i32 {
    if !(16..=50331648).contains(&len) {
        return 2;
    }
    let (Ok(path), Ok(name)) = (CStr::from_ptr(path).to_str(), CStr::from_ptr(name).to_str())
    else {
        return 2;
    };
    let Ok(file) = File::open(path) else { return 2 };
    let Ok(mut archive) = ZipArchive::new(file) else {
        return 1;
    };
    let Ok(mut page) = archive.by_name(name) else {
        return 1;
    };
    if page.crc32() != crc || page.size() != len as u64 {
        return 2;
    }
    for chunk in std::slice::from_raw_parts_mut(dest, len).chunks_mut(65536) {
        if cancelled() != 0 || page.read_exact(chunk).is_err() {
            return 2;
        }
    }
    if matches!(page.read(&mut [0]), Ok(0)) {
        0
    } else {
        2
    }
}

// ArkTS supplies the exact range from its persisted ZIP index (including mounted files).
#[no_mangle]
pub unsafe extern "C" fn nh_unpack(
    src: *const u8,
    n: usize,
    deflate: bool,
    dest: *mut u8,
    len: usize,
    crc: u32,
) -> bool {
    if n == 0 || !(1..=50331648).contains(&len) {
        return false;
    }
    let input = std::slice::from_raw_parts(src, n);
    let out = std::slice::from_raw_parts_mut(dest, len);
    unpack(input, deflate, out, crc)
}

fn unpack(input: &[u8], deflate: bool, out: &mut [u8], crc: u32) -> bool {
    if deflate {
        use flate2::{Decompress, FlushDecompress, Status};
        let mut inflater = Decompress::new(false);
        if !matches!(
            inflater.decompress(input, out, FlushDecompress::Finish),
            Ok(Status::StreamEnd)
        ) || inflater.total_in() != input.len() as u64
            || inflater.total_out() != out.len() as u64
        {
            return false;
        }
    } else if input.len() == out.len() {
        out.copy_from_slice(input)
    } else {
        return false;
    }
    crc32fast::hash(out) == crc
}

#[no_mangle]
pub unsafe extern "C" fn nh_crc32(previous: u32, data: *const u8, len: usize) -> u32 {
    if len == 0 {
        return previous;
    }
    let mut crc = crc32fast::Hasher::new_with_initial(previous);
    crc.update(std::slice::from_raw_parts(data, len));
    crc.finalize()
}

#[test]
fn archive_samples() {
    let sample = |name: &str| {
        let path = format!("samples/{name}.cbz");
        open(File::open(&path).unwrap(), &path)
    };
    assert!(sample("pages").is_some());
    assert!(sample("truncated").is_none());
}
