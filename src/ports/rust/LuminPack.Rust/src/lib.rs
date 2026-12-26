//! Checked whole-document bindings to a generated LuminPack model library.
pub mod direct;
#[cfg(feature = "values")]
pub mod json_contract;
pub mod primitive;
use libloading::Library;
use std::{
    ffi::{c_char, c_void},
    path::Path,
    ptr::NonNull,
};

#[derive(Clone, Copy)]
#[repr(i32)]
pub enum Format {
    Binary,
    Utf8,
    Utf16,
}

type Read =
    unsafe extern "C" fn(*const u8, usize, i32, *mut *mut c_void, *mut c_char, usize) -> i32;
type Write =
    unsafe extern "C" fn(*const c_void, *mut u8, usize, i32, *mut usize, *mut c_char, usize) -> i32;
type Transcode = unsafe extern "C" fn(
    *const u8,
    usize,
    i32,
    *mut u8,
    usize,
    i32,
    *mut usize,
    *mut c_char,
    usize,
) -> i32;
type Free = unsafe extern "C" fn(*mut c_void);

/// Decode only the supplied error buffer, even when the native message fills every byte.
fn native_error(buffer: &[u8]) -> String {
    let end = buffer
        .iter()
        .position(|&byte| byte == 0)
        .unwrap_or(buffer.len());
    String::from_utf8_lossy(&buffer[..end]).into_owned()
}

fn written_prefix(output: &[u8], written: usize) -> Result<&[u8], String> {
    output
        .get(..written)
        .ok_or_else(|| "Invalid native result length".into())
}

pub struct Codec {
    read: Read,
    write: Write,
    free: Free,
    transcode: Option<Transcode>,
    _library: Library,
}

pub struct Document<'a> {
    codec: &'a Codec,
    value: NonNull<c_void>,
}

impl Codec {
    /// Constructs a native document from a value with the model's JSON representation.
    #[cfg(feature = "values")]
    pub fn from_value<T: serde::Serialize>(&self, value: &T) -> Result<Document<'_>, String> {
        let input = serde_json::to_vec(value).map_err(|e| e.to_string())?;
        self.decode(&input, Format::Utf8)
    }

    /// # Safety
    /// The path and its dependencies must be trusted libraries implementing the LuminPack model ABI.
    pub unsafe fn load(path: impl AsRef<Path>) -> Result<Self, String> {
        let lib = Library::new(path.as_ref()).map_err(|e| e.to_string())?;
        let abi = lib
            .get::<unsafe extern "C" fn() -> u32>(b"lp_abi")
            .map_err(|e| e.to_string())?;
        if abi() != 1 {
            return Err("Unsupported LuminPack model ABI".into());
        }
        Ok(Self {
            read: *lib.get(b"lp_read").map_err(|e| e.to_string())?,
            write: *lib.get(b"lp_write").map_err(|e| e.to_string())?,
            free: *lib.get(b"lp_free").map_err(|e| e.to_string())?,
            // The original ABI 1 libraries only export the document operations.
            transcode: lib.get::<Transcode>(b"lp_transcode").ok().map(|f| *f),
            _library: lib,
        })
    }

    pub fn decode(&self, input: &[u8], format: Format) -> Result<Document<'_>, String> {
        let mut err = [0u8; 256];
        let mut value = std::ptr::null_mut();
        unsafe {
            if (self.read)(
                input.as_ptr(),
                input.len(),
                format as i32,
                &mut value,
                err.as_mut_ptr().cast(),
                err.len(),
            ) != 0
            {
                return Err(native_error(&err));
            }
        }
        Ok(Document {
            codec: self,
            value: NonNull::new(value).ok_or("Missing document")?,
        })
    }
}

impl Document<'_> {
    /// Materializes an application value using caller-owned UTF-8 scratch space.
    #[cfg(feature = "values")]
    pub fn to_value<T: serde::de::DeserializeOwned>(
        &self,
        scratch: &mut [u8],
    ) -> Result<T, String> {
        serde_json::from_slice(self.encode_into(scratch, Format::Utf8)?).map_err(|e| e.to_string())
    }

    /// Returns the written prefix. On error the destination may be partially written.
    pub fn encode_into<'b>(
        &self,
        output: &'b mut [u8],
        format: Format,
    ) -> Result<&'b [u8], String> {
        let mut err = [0u8; 256];
        let mut written = 0;
        unsafe {
            if (self.codec.write)(
                self.value.as_ptr(),
                output.as_mut_ptr(),
                output.len(),
                format as i32,
                &mut written,
                err.as_mut_ptr().cast(),
                err.len(),
            ) != 0
            {
                return Err(native_error(&err));
            }
        }
        written_prefix(output, written)
    }
}

impl Drop for Document<'_> {
    fn drop(&mut self) {
        unsafe { (self.codec.free)(self.value.as_ptr()) }
    }
}

#[cfg(test)]
mod tests {
    use super::{native_error, written_prefix};

    #[test]
    fn native_result_is_bounded_by_the_destination() {
        assert_eq!(written_prefix(b"abc", 2).unwrap(), b"ab");
        assert_eq!(written_prefix(b"", 0).unwrap(), b"");
        assert!(written_prefix(b"abc", 4).is_err());
        assert!(written_prefix(b"", usize::MAX).is_err());
    }

    #[test]
    fn native_messages_stop_at_the_first_zero_or_the_end() {
        assert_eq!(native_error(b"bad input\0unused"), "bad input");
        assert_eq!(native_error(&[b'x'; 256]), "x".repeat(256));
        assert_eq!(native_error(&[0xff, 0]), "\u{fffd}");
        assert_eq!(native_error(&[]), "");
    }
}
