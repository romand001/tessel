use std::collections::BTreeMap;
use std::fmt;

pub const MAX_NESTING_DEPTH: usize = 16;

#[derive(Debug, Clone, PartialEq, Eq)]
pub struct CborError(pub String);

impl fmt::Display for CborError {
    fn fmt(&self, f: &mut fmt::Formatter<'_>) -> fmt::Result {
        write!(f, "{}", self.0)
    }
}

impl std::error::Error for CborError {}

/// Canonical RFC 8949 CBOR value matching C# `CborValue` and Swift `CborValue` byte-for-byte.
#[derive(Debug, Clone, PartialEq)]
pub enum CborValue {
    Null,
    Bool(bool),
    Int(i64),
    UInt(u64),
    Float64(f64),
    Bytes(Vec<u8>),
    Text(String),
    Array(Vec<CborValue>),
    IntMap(BTreeMap<u64, CborValue>),
}

impl CborValue {
    pub fn from_i64(v: i64) -> Self {
        if v >= 0 {
            Self::UInt(v as u64)
        } else {
            Self::Int(v)
        }
    }

    pub fn from_opt_f64(v: Option<f64>) -> Self {
        match v {
            Some(d) if d.is_finite() => Self::Float64(if d == 0.0 { 0.0 } else { d }),
            _ => Self::Null,
        }
    }

    pub fn from_safe_f64(v: f64) -> Self {
        let d = if v.is_finite() { v } else { 0.0 };
        Self::Float64(if d == 0.0 { 0.0 } else { d })
    }

    pub fn from_opt_str(v: Option<&str>) -> Self {
        match v {
            Some(s) => Self::Text(s.to_string()),
            None => Self::Null,
        }
    }

    pub fn from_opt_i64(v: Option<i64>) -> Self {
        match v {
            Some(x) => Self::from_i64(x),
            None => Self::Null,
        }
    }

    pub fn from_opt_bool(v: Option<bool>) -> Self {
        match v {
            Some(b) => Self::Bool(b),
            None => Self::Null,
        }
    }

    pub fn as_bool(&self) -> Result<bool, CborError> {
        match self {
            Self::Bool(b) => Ok(*b),
            _ => Err(CborError("Expected CBOR bool".into())),
        }
    }

    pub fn as_i64(&self) -> Result<i64, CborError> {
        match self {
            Self::Int(v) => Ok(*v),
            Self::UInt(u) if *u <= i64::MAX as u64 => Ok(*u as i64),
            _ => Err(CborError("Expected CBOR int64".into())),
        }
    }

    pub fn as_u64(&self) -> Result<u64, CborError> {
        match self {
            Self::UInt(u) => Ok(*u),
            Self::Int(v) if *v >= 0 => Ok(*v as u64),
            _ => Err(CborError("Expected CBOR uint64".into())),
        }
    }

    pub fn as_i32(&self) -> Result<i32, CborError> {
        let v = self.as_i64()?;
        i32::try_from(v).map_err(|_| CborError(format!("CBOR integer {v} out of i32 range")))
    }

    pub fn as_f64(&self) -> Result<f64, CborError> {
        match self {
            Self::Float64(d) => Ok(*d),
            Self::UInt(u) => Ok(*u as f64),
            Self::Int(i) => Ok(*i as f64),
            _ => Err(CborError("Expected CBOR number".into())),
        }
    }

    pub fn as_opt_f64(&self) -> Result<Option<f64>, CborError> {
        match self {
            Self::Null => Ok(None),
            other => Ok(Some(other.as_f64()?)),
        }
    }

    pub fn as_opt_i64(&self) -> Result<Option<i64>, CborError> {
        match self {
            Self::Null => Ok(None),
            other => Ok(Some(other.as_i64()?)),
        }
    }

    pub fn as_opt_i32(&self) -> Result<Option<i32>, CborError> {
        match self {
            Self::Null => Ok(None),
            other => Ok(Some(other.as_i32()?)),
        }
    }

    pub fn as_opt_bool(&self) -> Result<Option<bool>, CborError> {
        match self {
            Self::Null => Ok(None),
            other => Ok(Some(other.as_bool()?)),
        }
    }

    pub fn as_opt_text(&self) -> Result<Option<String>, CborError> {
        match self {
            Self::Null => Ok(None),
            other => Ok(Some(other.as_text()?.to_string())),
        }
    }

    pub fn as_text(&self) -> Result<&str, CborError> {
        match self {
            Self::Text(s) => Ok(s.as_str()),
            _ => Err(CborError("Expected CBOR text".into())),
        }
    }

    pub fn as_array(&self) -> Result<&[CborValue], CborError> {
        match self {
            Self::Array(arr) => Ok(arr.as_slice()),
            _ => Err(CborError("Expected CBOR array".into())),
        }
    }

    pub fn as_int_map(&self) -> Result<&BTreeMap<u64, CborValue>, CborError> {
        match self {
            Self::IntMap(m) => Ok(m),
            _ => Err(CborError("Expected CBOR integer map".into())),
        }
    }
}

/// Encodes a `CborValue` into canonical RFC 8949 bytes.
pub fn encode(value: &CborValue) -> Result<Vec<u8>, CborError> {
    let mut out = Vec::with_capacity(256);
    write_value(&mut out, value, 0)?;
    Ok(out)
}

/// Decodes a canonical RFC 8949 CBOR value rejecting truncated, deeply nested, invalid UTF-8, or trailing bytes.
pub fn decode(data: &[u8]) -> Result<CborValue, CborError> {
    if data.is_empty() {
        return Err(CborError("Empty CBOR payload".into()));
    }
    let mut offset = 0;
    let value = read_value(data, &mut offset, 0)?;
    if offset != data.len() {
        return Err(CborError(format!(
            "Unexpected {} trailing byte(s) after CBOR value",
            data.len() - offset
        )));
    }
    Ok(value)
}

fn write_value(out: &mut Vec<u8>, value: &CborValue, depth: usize) -> Result<(), CborError> {
    if depth > MAX_NESTING_DEPTH {
        return Err(CborError(format!(
            "CBOR nesting depth exceeds limit of {MAX_NESTING_DEPTH}"
        )));
    }

    match value {
        CborValue::Null => out.push(0xF6),
        CborValue::Bool(false) => out.push(0xF4),
        CborValue::Bool(true) => out.push(0xF5),
        CborValue::UInt(u) => write_type_and_arg(out, 0, *u),
        CborValue::Int(v) => {
            if *v >= 0 {
                write_type_and_arg(out, 0, *v as u64);
            } else {
                // Overflow-safe even for i64::MIN: -(*v + 1) fits in i64 >= 0.
                let encoded = (-((*v) + 1)) as u64;
                write_type_and_arg(out, 1, encoded);
            }
        }
        CborValue::Float64(d) => {
            if !d.is_finite() {
                return Err(CborError(
                    "Non-finite float values are not permitted in canonical tessel-wire/1 CBOR"
                        .into(),
                ));
            }
            let normalized = if *d == 0.0 { 0.0 } else { *d };
            out.push(0xFB);
            out.extend_from_slice(&normalized.to_bits().to_be_bytes());
        }
        CborValue::Bytes(bytes) => {
            write_type_and_arg(out, 2, bytes.len() as u64);
            out.extend_from_slice(bytes);
        }
        CborValue::Text(text) => {
            let bytes = text.as_bytes();
            write_type_and_arg(out, 3, bytes.len() as u64);
            out.extend_from_slice(bytes);
        }
        CborValue::Array(items) => {
            write_type_and_arg(out, 4, items.len() as u64);
            for item in items {
                write_value(out, item, depth + 1)?;
            }
        }
        CborValue::IntMap(map) => {
            // BTreeMap yields strictly ascending u64 keys automatically
            write_type_and_arg(out, 5, map.len() as u64);
            for (k, v) in map {
                write_type_and_arg(out, 0, *k);
                write_value(out, v, depth + 1)?;
            }
        }
    }
    Ok(())
}

fn write_type_and_arg(out: &mut Vec<u8>, major: u8, arg: u64) {
    let prefix = major << 5;
    if arg < 24 {
        out.push(prefix | (arg as u8));
    } else if arg <= u8::MAX as u64 {
        out.push(prefix | 24);
        out.push(arg as u8);
    } else if arg <= u16::MAX as u64 {
        out.push(prefix | 25);
        out.extend_from_slice(&(arg as u16).to_be_bytes());
    } else if arg <= u32::MAX as u64 {
        out.push(prefix | 26);
        out.extend_from_slice(&(arg as u32).to_be_bytes());
    } else {
        out.push(prefix | 27);
        out.extend_from_slice(&arg.to_be_bytes());
    }
}

fn read_value(data: &[u8], offset: &mut usize, depth: usize) -> Result<CborValue, CborError> {
    if depth > MAX_NESTING_DEPTH {
        return Err(CborError(format!(
            "CBOR nesting depth exceeds limit of {MAX_NESTING_DEPTH}"
        )));
    }
    if *offset >= data.len() {
        return Err(CborError("Unexpected end of CBOR input".into()));
    }

    let initial = data[*offset];
    *offset += 1;
    let major = initial >> 5;
    let ai = initial & 0x1F;
    if ai >= 28 {
        return Err(CborError(format!("Unsupported CBOR additional info {ai}")));
    }

    match major {
        0 => Ok(CborValue::UInt(read_arg(data, offset, ai)?)),
        1 => {
            let arg = read_arg(data, offset, ai)?;
            if arg > i64::MAX as u64 {
                return Err(CborError("CBOR negative integer overflows i64".into()));
            }
            Ok(CborValue::Int(-1 - (arg as i64)))
        }
        2 => {
            let len = read_len(data, offset, ai)?;
            ensure_avail(data, *offset, len)?;
            let slice = data[*offset..*offset + len].to_vec();
            *offset += len;
            Ok(CborValue::Bytes(slice))
        }
        3 => {
            let len = read_len(data, offset, ai)?;
            ensure_avail(data, *offset, len)?;
            let slice = &data[*offset..*offset + len];
            *offset += len;
            let text = std::str::from_utf8(slice)
                .map_err(|_| CborError("Invalid UTF-8 in CBOR text string".into()))?;
            Ok(CborValue::Text(text.to_string()))
        }
        4 => {
            let count = read_len(data, offset, ai)?;
            if count > data.len() - *offset {
                return Err(CborError(
                    "CBOR array count exceeds remaining input bytes".into(),
                ));
            }
            let mut items = Vec::with_capacity(count);
            for _ in 0..count {
                items.push(read_value(data, offset, depth + 1)?);
            }
            Ok(CborValue::Array(items))
        }
        5 => {
            let count = read_len(data, offset, ai)?;
            if count > (data.len() - *offset) / 2 {
                return Err(CborError(
                    "CBOR map count exceeds remaining input bytes".into(),
                ));
            }
            let mut map = BTreeMap::new();
            for _ in 0..count {
                let key_val = read_value(data, offset, depth + 1)?;
                let key = match key_val {
                    CborValue::UInt(u) => u,
                    _ => {
                        return Err(CborError(
                            "tessel-wire/1 maps require unsigned integer keys".into(),
                        ))
                    }
                };
                let entry_val = read_value(data, offset, depth + 1)?;
                if map.insert(key, entry_val).is_some() {
                    return Err(CborError(format!("Duplicate CBOR map key {key}")));
                }
            }
            Ok(CborValue::IntMap(map))
        }
        7 => match ai {
            20 => Ok(CborValue::Bool(false)),
            21 => Ok(CborValue::Bool(true)),
            22 => Ok(CborValue::Null),
            25 => {
                ensure_avail(data, *offset, 2)?;
                let bits = u16::from_be_bytes([data[*offset], data[*offset + 1]]);
                *offset += 2;
                let d = decode_half(bits);
                if !d.is_finite() {
                    return Err(CborError("Non-finite float16 is not permitted".into()));
                }
                Ok(CborValue::Float64(if d == 0.0 { 0.0 } else { d }))
            }
            26 => {
                ensure_avail(data, *offset, 4)?;
                let bits = u32::from_be_bytes([
                    data[*offset],
                    data[*offset + 1],
                    data[*offset + 2],
                    data[*offset + 3],
                ]);
                *offset += 4;
                let d = f32::from_bits(bits) as f64;
                if !d.is_finite() {
                    return Err(CborError("Non-finite float32 is not permitted".into()));
                }
                Ok(CborValue::Float64(if d == 0.0 { 0.0 } else { d }))
            }
            27 => {
                ensure_avail(data, *offset, 8)?;
                let bits = u64::from_be_bytes([
                    data[*offset],
                    data[*offset + 1],
                    data[*offset + 2],
                    data[*offset + 3],
                    data[*offset + 4],
                    data[*offset + 5],
                    data[*offset + 6],
                    data[*offset + 7],
                ]);
                *offset += 8;
                let d = f64::from_bits(bits);
                if !d.is_finite() {
                    return Err(CborError("Non-finite float64 is not permitted".into()));
                }
                Ok(CborValue::Float64(if d == 0.0 { 0.0 } else { d }))
            }
            _ => Err(CborError(format!(
                "Unsupported CBOR simple/float value ai={ai}"
            ))),
        },
        _ => Err(CborError(format!("Unsupported CBOR major type {major}"))),
    }
}

fn read_arg(data: &[u8], offset: &mut usize, ai: u8) -> Result<u64, CborError> {
    if ai < 24 {
        return Ok(ai as u64);
    }
    match ai {
        24 => {
            ensure_avail(data, *offset, 1)?;
            let v = data[*offset] as u64;
            *offset += 1;
            Ok(v)
        }
        25 => {
            ensure_avail(data, *offset, 2)?;
            let v = u16::from_be_bytes([data[*offset], data[*offset + 1]]) as u64;
            *offset += 2;
            Ok(v)
        }
        26 => {
            ensure_avail(data, *offset, 4)?;
            let v = u32::from_be_bytes([
                data[*offset],
                data[*offset + 1],
                data[*offset + 2],
                data[*offset + 3],
            ]) as u64;
            *offset += 4;
            Ok(v)
        }
        27 => {
            ensure_avail(data, *offset, 8)?;
            let v = u64::from_be_bytes([
                data[*offset],
                data[*offset + 1],
                data[*offset + 2],
                data[*offset + 3],
                data[*offset + 4],
                data[*offset + 5],
                data[*offset + 6],
                data[*offset + 7],
            ]);
            *offset += 8;
            Ok(v)
        }
        _ => Err(CborError(format!("Invalid CBOR arg ai={ai}"))),
    }
}

fn read_len(data: &[u8], offset: &mut usize, ai: u8) -> Result<usize, CborError> {
    let raw = read_arg(data, offset, ai)?;
    usize::try_from(raw).map_err(|_| CborError(format!("CBOR length {raw} exceeds usize")))
}

fn ensure_avail(data: &[u8], offset: usize, count: usize) -> Result<(), CborError> {
    if offset.saturating_add(count) > data.len() {
        return Err(CborError("Truncated CBOR input".into()));
    }
    Ok(())
}

fn decode_half(bits: u16) -> f64 {
    let sign = if (bits & 0x8000) != 0 { -1.0 } else { 1.0 };
    let exp = ((bits >> 10) & 0x1F) as i32;
    let mant = (bits & 0x03FF) as f64;
    if exp == 0 {
        sign * mant * 2.0f64.powi(-24)
    } else if exp == 31 {
        if mant == 0.0 {
            sign * f64::INFINITY
        } else {
            f64::NAN
        }
    } else {
        sign * (mant + 1024.0) * 2.0f64.powi(exp - 25)
    }
}
