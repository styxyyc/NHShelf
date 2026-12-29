use super::*;
use std::io::{Seek, SeekFrom};
use zip::CompressionMethod;

#[no_mangle]
pub extern "C" fn nh_abi_version() -> u32 {
    1
}

// zip 4.x keys the directory by decoded name. Reject collapsed duplicate entries
// instead of silently returning a different central-directory ordinal to Swift.
fn raw(file: File) -> Option<Book> {
    let mut directory = file.try_clone().ok()?;
    let mut zip = ZipArchive::new(file).ok()?;
    if zip.len() > 21000 {
        return None;
    }
    let mut offset = zip.central_directory_start();
    for index in 0..zip.len() {
        if zip.by_index_raw(index).ok()?.central_header_start() != offset {
            return None;
        }
        directory.seek(SeekFrom::Start(offset + 28)).ok()?;
        let mut lengths = [0; 6];
        directory.read_exact(&mut lengths).ok()?;
        offset += 46
            + lengths
                .chunks_exact(2)
                .map(|p| u16::from_le_bytes([p[0], p[1]]) as u64)
                .sum::<u64>();
    }
    Some(Book {
        info: Default::default(),
        zip,
        pages: Vec::new(),
        buffer: Vec::new(),
    })
}

#[no_mangle]
pub unsafe extern "C" fn nh_raw_open(
    path: *const c_char,
    out: *mut *mut Book,
    count: *mut usize,
) -> i32 {
    *out = ptr::null_mut();
    *count = 0;
    let Ok(path) = CStr::from_ptr(path).to_str() else {
        return 1;
    };
    let Ok(file) = File::open(path) else { return 1 };
    let Some(book) = raw(file) else { return 2 };
    *count = book.zip.len();
    *out = Box::into_raw(Box::new(book));
    0
}

#[repr(C)]
pub struct Entry {
    name: *const u8,
    name_len: usize,
    size: u64,
    compressed: u64,
    crc: u32,
    method: u16,
    directory: bool,
    encrypted: bool,
}

#[no_mangle]
pub unsafe extern "C" fn nh_raw_info(book: &mut Book, index: usize, out: *mut Entry) -> bool {
    let Ok(entry) = book.zip.by_index_raw(index) else {
        return false;
    };
    book.buffer.clear();
    book.buffer.extend_from_slice(entry.name().as_bytes());
    *out = Entry {
        name: book.buffer.as_ptr(),
        name_len: book.buffer.len(),
        size: entry.size(),
        compressed: entry.compressed_size(),
        crc: entry.crc32(),
        method: match entry.compression() {
            CompressionMethod::Stored => 0,
            CompressionMethod::Deflated => 8,
            _ => u16::MAX,
        },
        directory: entry.is_dir(),
        encrypted: entry.encrypted(),
    };
    true
}

#[no_mangle]
pub unsafe extern "C" fn nh_raw_read(
    book: &mut Book,
    index: usize,
    crc: u32,
    dest: *mut u8,
    len: usize,
) -> bool {
    let Ok(mut entry) = book.zip.by_index_raw(index) else {
        return false;
    };
    if entry.is_dir()
        || entry.encrypted()
        || entry.size() != len as u64
        || entry.crc32() != crc
        || !(1..=50331648).contains(&len)
        || !(1..=50397184).contains(&entry.compressed_size())
    {
        return false;
    }
    let out = std::slice::from_raw_parts_mut(dest, len);
    match entry.compression() {
        CompressionMethod::Stored => {
            entry.compressed_size() == entry.size()
                && entry.read_exact(out).is_ok()
                && crc32fast::hash(out) == crc
        }
        CompressionMethod::Deflated => {
            book.buffer.resize(entry.compressed_size() as usize, 0);
            entry.read_exact(&mut book.buffer).is_ok() && unpack(&book.buffer, true, out, crc)
        }
        _ => false,
    }
}

#[cfg(test)]
mod tests {
    use super::*;
    use std::ffi::CString;
    use std::io::Write;
    use zip::{write::SimpleFileOptions, ZipWriter};

    #[test]
    fn raw_directory_and_stream() {
        let path = std::env::temp_dir().join(format!("nh-raw-{}.zip", std::process::id()));
        let mut writer = ZipWriter::new(File::create(&path).unwrap());
        let names = ["notes.txt", "10.heic", "2.heif", "1.tiff"];
        for (i, name) in names.iter().enumerate() {
            let method = if i == 2 {
                CompressionMethod::Stored
            } else {
                CompressionMethod::Deflated
            };
            writer
                .start_file(
                    *name,
                    SimpleFileOptions::default().compression_method(method),
                )
                .unwrap();
            writer.write_all(&[i as u8; 4096]).unwrap();
        }
        drop(writer.finish().unwrap());
        let cpath = CString::new(path.to_str().unwrap()).unwrap();
        unsafe {
            let mut book = ptr::null_mut();
            let mut count = 0;
            assert_eq!(nh_raw_open(cpath.as_ptr(), &mut book, &mut count), 0);
            assert_eq!(count, 4);
            let mut meta = std::mem::MaybeUninit::uninit();
            assert!(!nh_raw_info(&mut *book, count, meta.as_mut_ptr()));
            for i in [3, 1, 2, 0] {
                assert!(nh_raw_info(&mut *book, i, meta.as_mut_ptr()));
                let e = meta.assume_init_ref();
                assert_eq!(
                    std::slice::from_raw_parts(e.name, e.name_len),
                    names[i].as_bytes()
                );
                let mut output = vec![0; e.size as usize];
                assert!(!nh_raw_read(
                    &mut *book,
                    i,
                    e.crc ^ 1,
                    output.as_mut_ptr(),
                    output.len()
                ));
                assert!(!nh_raw_read(
                    &mut *book,
                    i,
                    e.crc,
                    output.as_mut_ptr(),
                    output.len() - 1
                ));
                assert!(nh_raw_read(
                    &mut *book,
                    i,
                    e.crc,
                    output.as_mut_ptr(),
                    output.len()
                ));
                assert_eq!(output, vec![i as u8; 4096]);
            }
            nh_close(book);
        }
        #[cfg(windows)]
        {
            use std::os::windows::fs::OpenOptionsExt;
            drop(
                File::options()
                    .read(true)
                    .share_mode(0)
                    .open(&path)
                    .unwrap(),
            );
        }
        std::fs::remove_file(path).unwrap();

        let mut compressed = flate2::write::DeflateEncoder::new(Vec::new(), Default::default());
        compressed.write_all(b"page").unwrap();
        let mut data = compressed.finish().unwrap();
        let crc = crc32fast::hash(b"page");
        let mut out = [0; 4];
        assert!(unpack(&data, true, &mut out, crc));
        assert!(!unpack(&data, true, &mut out, crc ^ 1));
        assert!(!unpack(&data[..data.len() - 1], true, &mut out, crc));
        data.push(0);
        assert!(!unpack(&data, true, &mut out, crc));
    }
}
