//! Checked little-endian primitives used by generated positional codecs.
use crate::{native_error, written_prefix, Codec, Format};
use std::collections::HashSet;
use std::hash::Hash;

pub struct Reader<'a> {
    remaining: &'a [u8],
    collection_limit: usize,
    string_limit: usize,
}

pub type Result<T> = std::result::Result<T, &'static str>;

impl<'a> Reader<'a> {
    #[inline]
    pub fn new(data: &'a [u8], collection_limit: usize, string_limit: usize) -> Self {
        Self {
            remaining: data,
            collection_limit,
            string_limit,
        }
    }

    #[inline]
    pub fn take(&mut self, size: usize) -> Result<&'a [u8]> {
        let (head, tail) = self
            .remaining
            .split_at_checked(size)
            .ok_or("Truncated binary input")?;
        self.remaining = tail;
        Ok(head)
    }

    #[inline]
    pub fn complete(&self) -> bool {
        self.remaining.is_empty()
    }

    #[inline]
    pub fn byte(&mut self) -> Result<u8> {
        Ok(self.take(1)?[0])
    }

    #[inline]
    pub fn boolean(&mut self) -> Result<bool> {
        match self.byte()? {
            0 => Ok(false),
            1 => Ok(true),
            _ => Err("Invalid boolean"),
        }
    }

    #[inline]
    pub fn int(&mut self) -> Result<i32> {
        Ok(i32::from_le_bytes(self.take(4)?.try_into().unwrap()))
    }

    #[inline]
    pub fn long(&mut self) -> Result<i64> {
        Ok(i64::from_le_bytes(self.take(8)?.try_into().unwrap()))
    }

    #[inline]
    pub fn float(&mut self) -> Result<f32> {
        Ok(f32::from_le_bytes(self.take(4)?.try_into().unwrap()))
    }

    #[inline]
    pub fn count(&mut self, minimum: usize) -> Result<Option<usize>> {
        let n = self.int()?;
        if n == -1 {
            return Ok(None);
        }
        let size = usize::try_from(n).map_err(|_| "Negative collection length")?;
        if size > self.collection_limit
            || size
                .checked_mul(minimum)
                .is_none_or(|n| n > self.remaining.len())
        {
            return Err("Invalid collection length");
        }
        Ok(Some(size))
    }

    #[inline]
    pub fn text(&mut self) -> Result<Option<String>> {
        let header = self.int()?;
        if header == -1 {
            return Ok(None);
        }
        let size = usize::try_from(header).map_err(|_| "Invalid string length")?;
        if size / 2 > self.string_limit {
            return Err("String exceeds configured limit");
        }
        if size & 1 != 0 {
            let bytes = self.take(size / 2)?;
            if bytes.is_ascii() {
                // ASCII validation above proves every copied byte is valid UTF-8.
                return Ok(Some(unsafe { String::from_utf8_unchecked(bytes.to_vec()) }));
            }
            return Ok(Some(bytes.iter().map(|&v| char::from(v)).collect()));
        }
        let units = self
            .take(size)?
            .chunks_exact(2)
            .map(|p| u16::from_le_bytes([p[0], p[1]]));
        char::decode_utf16(units)
            .collect::<std::result::Result<String, _>>()
            .map(Some)
            .map_err(|_| "Isolated surrogate cannot be represented by String")
    }
}

/// Integer-key dictionaries expose ordered pairs. Validate keys in wire order,
/// keeping the entire byte domain in four words and hashing all other keys.
#[doc(hidden)]
#[derive(Default)]
pub struct IntegerKeys<K> {
    bytes: [u64; 4],
    other: Option<HashSet<K>>,
}

impl<K: Copy + Eq + Hash + Into<i64>> IntegerKeys<K> {
    #[inline]
    pub fn check(&mut self, key: K) -> Result<()> {
        let absent = if let Ok(byte) = u8::try_from(key.into()) {
            let word = &mut self.bytes[usize::from(byte >> 6)];
            let bit = 1u64 << (byte & 63);
            let absent = *word & bit == 0;
            *word |= bit;
            absent
        } else {
            self.other.get_or_insert_with(HashSet::new).insert(key)
        };
        if absent {
            Ok(())
        } else {
            Err("Duplicate key")
        }
    }
}

/// Use the model's single-call operation when both sides of a generated
/// conversion are known. Older ABI 1 models keep their document lifetime.
#[doc(hidden)]
pub fn transcode<'a>(
    codec: &Codec,
    input: &[u8],
    source: Format,
    output: &'a mut [u8],
    target: Format,
) -> std::result::Result<&'a [u8], String> {
    let Some(convert) = codec.transcode else {
        return codec.decode(input, source)?.encode_into(output, target);
    };
    let mut err = [0u8; 256];
    let mut written = 0;
    // The codec keeps the loaded function alive and both slices remain
    // borrowed for the entire call. No native handle escapes the conversion.
    let status = unsafe {
        convert(
            input.as_ptr(),
            input.len(),
            source as i32,
            output.as_mut_ptr(),
            output.len(),
            target as i32,
            &mut written,
            err.as_mut_ptr().cast(),
            err.len(),
        )
    };
    if status != 0 {
        return Err(native_error(&err));
    }
    written_prefix(output, written)
}

#[inline]
pub fn write_count(out: &mut Vec<u8>, n: usize) -> Result<()> {
    out.extend_from_slice(
        &i32::try_from(n)
            .map_err(|_| "Collection too large")?
            .to_le_bytes(),
    );
    Ok(())
}

#[inline]
pub fn write_text(out: &mut Vec<u8>, value: Option<&str>) -> Result<()> {
    let Some(s) = value else {
        out.extend_from_slice(&(-1i32).to_le_bytes());
        return Ok(());
    };
    if s.is_ascii() {
        let n = i32::try_from(s.len())
            .ok()
            .and_then(|n| n.checked_mul(2))
            .ok_or("String too large")?;
        out.reserve(4 + s.len());
        out.extend_from_slice(&(n | i32::from(n != 0)).to_le_bytes());
        out.extend_from_slice(s.as_bytes());
    } else {
        let latin = s.chars().all(|c| u32::from(c) <= 255);
        let units = i32::try_from(s.encode_utf16().count())
            .ok()
            .and_then(|n| n.checked_mul(2))
            .ok_or("String too large")?;
        out.extend_from_slice(&(units | i32::from(latin)).to_le_bytes());
        if latin {
            out.extend(s.chars().map(|c| c as u8));
        } else {
            for c in s.encode_utf16() {
                out.extend_from_slice(&c.to_le_bytes());
            }
        }
    }
    Ok(())
}

#[cfg(test)]
mod tests {
    use super::*;

    #[test]
    fn numeric_keys_preserve_the_full_domain() {
        let mut keys = IntegerKeys::default();
        for value in (0..=255i64).rev() {
            keys.check(value).unwrap();
        }
        assert!(keys.other.is_none());
        for value in [256, -1, i64::MIN, i64::MAX, 1 << 32] {
            keys.check(value).unwrap();
        }
        for duplicate in [0, 63, 64, 255, -1, 256, i64::MIN, i64::MAX, 1 << 32] {
            assert_eq!(keys.check(duplicate), Err("Duplicate key"));
        }
    }

    #[test]
    fn strings_match_length_profile_bytes() {
        for (text, bytes) in [
            (None, vec![255, 255, 255, 255]),
            (Some(""), vec![0, 0, 0, 0]),
            (Some("é"), vec![3, 0, 0, 0, 233]),
            (Some("💡"), vec![4, 0, 0, 0, 0x3d, 0xd8, 0xa1, 0xdc]),
        ] {
            let mut out = Vec::new();
            write_text(&mut out, text).unwrap();
            assert_eq!(out, bytes);
            let mut reader = Reader::new(&out, 2, 2);
            assert_eq!(reader.text().unwrap().as_deref(), text);
            assert!(reader.complete());
        }
    }

    #[test]
    fn readers_enforce_bounds_before_materializing_values() {
        assert!(Reader::new(&[2], 0, 0).boolean().is_err());
        assert!(Reader::new(&[1, 0, 0, 0], 4, 4).count(4).is_err());
        assert!(Reader::new(&[2, 0, 0, 0, 0, 0], 1, 2).count(1).is_err());
        assert!(Reader::new(&[3, 0, 0, 0, 65], 1, 0).text().is_err());
        assert!(Reader::new(&[2, 0, 0, 0, 0, 216], 1, 1).text().is_err());
    }
}
