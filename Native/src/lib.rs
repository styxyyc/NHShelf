//! Local, synchronous full-resolution decoders. No files, callbacks or retained pointers.
use std::{io::Cursor, panic::catch_unwind, slice};

const PNG_RGB: u32 = 1;
const WEBP: u32 = 2;
const SOURCE_LIMIT: usize = 64 * 1024 * 1024;

fn rgb_png(data: &[u8], width: u32, height: u32, output: &mut [u8]) -> Option<()> {
    let mut decoder = png::Decoder::new(Cursor::new(data));
    decoder.set_limits(png::Limits { bytes: SOURCE_LIMIT });
    decoder.set_ignore_text_chunk(true);
    decoder.set_ignore_iccp_chunk(true);
    let mut reader = decoder.read_info().ok()?;
    let info = reader.info();
    if info.width != width || info.height != height
        || info.color_type != png::ColorType::Rgb || info.bit_depth != png::BitDepth::Eight
        || info.interlaced || info.trns.is_some() || info.animation_control.is_some()
    {
        return None;
    }

    // Stream one scanline into the locked WPF buffer. No full-frame RGB staging copy.
    for dst in output.chunks_exact_mut(width as usize * 4) {
        let row = reader.next_row().ok()??;
        if row.data().len() != width as usize * 3 {
            return None;
        }
        for (rgb, bgra) in row.data().chunks_exact(3).zip(dst.chunks_exact_mut(4)) {
            bgra.copy_from_slice(&[rgb[2], rgb[1], rgb[0], 255]);
        }
    }
    reader.finish().ok()
}

fn webp(data: &[u8], width: u32, height: u32, output: &mut [u8]) -> Option<()> {
    use libwebp_sys::*;
    let mut config = WebPDecoderConfig::new().ok()?;
    // SAFETY: both buffers belong to this call. libwebp validates the compressed
    // input and checks the dimensions again against the external buffer size.
    unsafe {
        if WebPGetFeatures(data.as_ptr(), data.len(), &mut config.input)
            != VP8StatusCode::VP8_STATUS_OK
            || config.input.width != width as i32 || config.input.height != height as i32
            || config.input.has_animation != 0 || config.input.has_alpha != 0
        {
            return None;
        }
        config.output.colorspace = WEBP_CSP_MODE::MODE_BGRA;
        config.output.is_external_memory = 1;
        config.output.u.RGBA = WebPRGBABuffer {
            rgba: output.as_mut_ptr(),
            stride: width as i32 * 4,
            size: output.len(),
        };
        config.options.use_threads = 1;
        let status = WebPDecode(data.as_ptr(), data.len(), &mut config);
        let good = status == VP8StatusCode::VP8_STATUS_OK
            && config.output.width == width as i32 && config.output.height == height as i32;
        WebPFreeDecBuffer(&mut config.output);
        good.then_some(())
    }
}

/// Returns 1 on success. On any other result the caller discards the destination.
///
/// # Safety
/// For the duration of the call, input must be readable for length bytes
/// and output exclusively writable for capacity initialized bytes. The
/// buffers must be pinned, contiguous and non-overlapping.
#[no_mangle]
pub unsafe extern "C" fn nhshelf_decode_bgra_v1(
    kind: u32, input: *const u8, length: usize, width: u32, height: u32,
    output: *mut u8, capacity: usize,
) -> i32 {
    if input.is_null() || output.is_null()
        || !(16..=SOURCE_LIMIT).contains(&length)
        || !(1..=3600).contains(&width) || !(1..=6400).contains(&height)
        || capacity != width as usize * height as usize * 4
        || (input as usize).checked_add(length).is_none()
        || (output as usize).checked_add(capacity).is_none()
        || ((input as usize) < (output as usize) + capacity
            && (output as usize) < (input as usize) + length)
    {
        return 0;
    }
    catch_unwind(|| {
        // SAFETY: the caller supplies two live allocations as documented above.
        let data = unsafe { slice::from_raw_parts(input, length) };
        let dst = unsafe { slice::from_raw_parts_mut(output, capacity) };
        match kind {
            PNG_RGB => rgb_png(data, width, height, dst),
            WEBP => webp(data, width, height, dst),
            _ => None,
        }.is_some() as i32
    }).unwrap_or(0)
}

#[cfg(test)]
mod tests {
    use super::*;

    fn png_bytes() -> Vec<u8> {
        let mut data = vec![];
        let mut encoder = png::Encoder::new(&mut data, 2, 1);
        encoder.set_color(png::ColorType::Rgb);
        let mut writer = encoder.write_header().unwrap();
        writer.write_image_data(&[17, 19, 23, 29, 31, 37]).unwrap();
        writer.finish().unwrap();
        data
    }

    #[test]
    fn channel_order_and_bounds() {
        let src = png_bytes();
        let mut scoped = [0x99; 12];
        unsafe {
            assert_eq!(nhshelf_decode_bgra_v1(PNG_RGB, src.as_ptr(), src.len(),
                2, 1, scoped[2..].as_mut_ptr(), 8), 1);
        }
        assert_eq!(scoped, [153,153,23,19,17,255,37,31,29,255,153,153]);
    }

    #[test]
    fn reject_invalid_layouts_and_truncation() {
        let src = png_bytes();
        let mut dst = [0; 8];
        unsafe {
            let ptr = dst.as_mut_ptr();
            for (kind,w,h,size) in [(1,2,1,7),(1,0,1,0),(1,1,2,8),(2,2,1,8),(3,2,1,8)] {
                assert_eq!(nhshelf_decode_bgra_v1(kind, src.as_ptr(), src.len(), w,h,ptr,size), 0);
            }
            for len in [0,8,16,32,src.len()/2,src.len()-6] {
                assert_eq!(nhshelf_decode_bgra_v1(1,src.as_ptr(),len,2,1,ptr,8),0);
            }
            assert_eq!(nhshelf_decode_bgra_v1(1,std::ptr::null(),16,2,1,ptr,8),0);
            assert_eq!(nhshelf_decode_bgra_v1(1,src.as_ptr(),src.len(),2,1,std::ptr::null_mut(),8),0);
        }
    }
}
