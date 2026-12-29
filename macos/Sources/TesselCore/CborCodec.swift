import Foundation

/// Error thrown when a CBOR or tessel-wire/1 payload is malformed, truncated, or violates canonical limits.
public enum CborFormatError: Error, Equatable, CustomStringConvertible, Sendable {
    case invalidData(String)

    public var description: String {
        switch self {
        case .invalidData(let msg): return msg
        }
    }
}

/// Immutable RFC 8949 CBOR value supporting the canonical tessel-wire/1 data model.
public enum CborValue: Equatable, Sendable {
    case null
    case bool(Bool)
    case int(Int64)
    case uint(UInt64)
    case float64(Double)
    case bytes(Data)
    case text(String)
    case array([CborValue])
    case intMap([UInt64: CborValue])

    public static func fromInt(_ value: Int) -> CborValue {
        value >= 0 ? .uint(UInt64(value)) : .int(Int64(value))
    }

    public static func fromInt64(_ value: Int64) -> CborValue {
        value >= 0 ? .uint(UInt64(value)) : .int(value)
    }

    public static func fromNullableDouble(_ value: Double?) -> CborValue {
        if let d = value, d.isFinite {
            return .float64(d == 0.0 ? 0.0 : d)
        }
        return .null
    }

    public static func fromNullableString(_ value: String?) -> CborValue {
        if let s = value { return .text(s) }
        return .null
    }

    public static func fromNullableInt(_ value: Int?) -> CborValue {
        if let v = value { return fromInt(v) }
        return .null
    }

    public static func fromNullableInt64(_ value: Int64?) -> CborValue {
        if let v = value { return fromInt64(v) }
        return .null
    }

    public static func fromNullableBool(_ value: Bool?) -> CborValue {
        if let b = value { return .bool(b) }
        return .null
    }

    public func asBool() throws -> Bool {
        if case .bool(let b) = self { return b }
        throw CborFormatError.invalidData("Expected CBOR bool.")
    }

    public func asInt64() throws -> Int64 {
        switch self {
        case .int(let v): return v
        case .uint(let u) where u <= UInt64(Int64.max): return Int64(u)
        default: throw CborFormatError.invalidData("Expected CBOR int64.")
        }
    }

    public func asUInt64() throws -> UInt64 {
        switch self {
        case .uint(let u): return u
        case .int(let v) where v >= 0: return UInt64(v)
        default: throw CborFormatError.invalidData("Expected CBOR uint64.")
        }
    }

    public func asInt() throws -> Int {
        let v = try asInt64()
        guard v >= Int64(Int32.min) && v <= Int64(Int32.max) else {
            throw CborFormatError.invalidData("CBOR integer \(v) out of Int32 range.")
        }
        return Int(v)
    }

    public func asDouble() throws -> Double {
        switch self {
        case .float64(let d): return d
        case .uint(let u): return Double(u)
        case .int(let i): return Double(i)
        default: throw CborFormatError.invalidData("Expected CBOR number.")
        }
    }

    public func asNullableDouble() throws -> Double? {
        if case .null = self { return nil }
        return try asDouble()
    }

    public func asNullableInt64() throws -> Int64? {
        if case .null = self { return nil }
        return try asInt64()
    }

    public func asNullableInt() throws -> Int? {
        if case .null = self { return nil }
        return try asInt()
    }

    public func asNullableBool() throws -> Bool? {
        if case .null = self { return nil }
        return try asBool()
    }

    public func asNullableText() throws -> String? {
        if case .null = self { return nil }
        return try asText()
    }

    public func asBytes() throws -> Data {
        if case .bytes(let d) = self { return d }
        throw CborFormatError.invalidData("Expected CBOR bytes.")
    }

    public func asText() throws -> String {
        if case .text(let s) = self { return s }
        throw CborFormatError.invalidData("Expected CBOR text.")
    }

    public func asArray() throws -> [CborValue] {
        if case .array(let arr) = self { return arr }
        throw CborFormatError.invalidData("Expected CBOR array.")
    }

    public func asIntMap() throws -> [UInt64: CborValue] {
        if case .intMap(let map) = self { return map }
        throw CborFormatError.invalidData("Expected CBOR integer map.")
    }
}

/// Zero-dependency RFC 8949 canonical CBOR encoder and decoder matching C# `CborCodec` and Rust `cbor` byte-for-byte.
public enum CborCodec {
    public static let maxNestingDepth: Int = 16

    public static func encode(_ value: CborValue) throws -> Data {
        var buffer = Data(capacity: 256)
        try writeValue(&buffer, value: value, depth: 0)
        return buffer
    }

    public static func decode(_ data: Data) throws -> CborValue {
        guard !data.isEmpty else {
            throw CborFormatError.invalidData("Empty CBOR payload.")
        }

        let bytes = [UInt8](data)
        var offset = 0
        let value = try readValue(bytes, offset: &offset, depth: 0)
        if offset != bytes.count {
            throw CborFormatError.invalidData("Unexpected \(bytes.count - offset) trailing byte(s) after CBOR value.")
        }
        return value
    }

    private static func writeValue(_ out: inout Data, value: CborValue, depth: Int) throws {
        if depth > maxNestingDepth {
            throw CborFormatError.invalidData("CBOR nesting depth exceeds limit of \(maxNestingDepth).")
        }

        switch value {
        case .null:
            out.append(0xF6)

        case .bool(let b):
            out.append(b ? 0xF5 : 0xF4)

        case .uint(let u):
            writeTypeAndArg(&out, majorType: 0, arg: u)

        case .int(let v):
            if v >= 0 {
                writeTypeAndArg(&out, majorType: 0, arg: UInt64(v))
            } else {
                // Safe even at Int64.min: -(v + 1) cannot overflow Int64.
                let encoded = UInt64(-(v + 1))
                writeTypeAndArg(&out, majorType: 1, arg: encoded)
            }

        case .float64(let d):
            guard d.isFinite else {
                throw CborFormatError.invalidData("Non-finite float values are not permitted in canonical tessel-wire/1 CBOR.")
            }
            let normalized = (d == 0.0) ? 0.0 : d
            out.append(0xFB)
            var be = normalized.bitPattern.bigEndian
            withUnsafeBytes(of: &be) { out.append(contentsOf: $0) }

        case .bytes(let b):
            writeTypeAndArg(&out, majorType: 2, arg: UInt64(b.count))
            out.append(b)

        case .text(let s):
            let utf8 = Data(s.utf8)
            writeTypeAndArg(&out, majorType: 3, arg: UInt64(utf8.count))
            out.append(utf8)

        case .array(let items):
            writeTypeAndArg(&out, majorType: 4, arg: UInt64(items.count))
            for item in items {
                try writeValue(&out, value: item, depth: depth + 1)
            }

        case .intMap(let map):
            let sortedKeys = map.keys.sorted()
            writeTypeAndArg(&out, majorType: 5, arg: UInt64(sortedKeys.count))
            for k in sortedKeys {
                writeTypeAndArg(&out, majorType: 0, arg: k)
                if let entry = map[k] {
                    try writeValue(&out, value: entry, depth: depth + 1)
                }
            }
        }
    }

    private static func writeTypeAndArg(_ out: inout Data, majorType: UInt8, arg: UInt64) {
        let prefix = majorType << 5
        if arg < 24 {
            out.append(prefix | UInt8(arg))
        } else if arg <= UInt64(UInt8.max) {
            out.append(prefix | 24)
            out.append(UInt8(arg))
        } else if arg <= UInt64(UInt16.max) {
            out.append(prefix | 25)
            var be = UInt16(arg).bigEndian
            withUnsafeBytes(of: &be) { out.append(contentsOf: $0) }
        } else if arg <= UInt64(UInt32.max) {
            out.append(prefix | 26)
            var be = UInt32(arg).bigEndian
            withUnsafeBytes(of: &be) { out.append(contentsOf: $0) }
        } else {
            out.append(prefix | 27)
            var be = arg.bigEndian
            withUnsafeBytes(of: &be) { out.append(contentsOf: $0) }
        }
    }

    private static func readValue(_ data: [UInt8], offset: inout Int, depth: Int) throws -> CborValue {
        if depth > maxNestingDepth {
            throw CborFormatError.invalidData("CBOR nesting depth exceeds limit of \(maxNestingDepth).")
        }
        guard offset < data.count else {
            throw CborFormatError.invalidData("Unexpected end of CBOR input.")
        }

        let initial = data[offset]
        offset += 1
        let majorType = initial >> 5
        let ai = initial & 0x1F

        if ai >= 28 {
            throw CborFormatError.invalidData("Unsupported CBOR additional info \(ai).")
        }

        switch majorType {
        case 0:
            let arg = try readArgument(data, offset: &offset, ai: ai)
            return .uint(arg)

        case 1:
            let arg = try readArgument(data, offset: &offset, ai: ai)
            if arg > UInt64(Int64.max) {
                throw CborFormatError.invalidData("CBOR negative integer overflows Int64.")
            }
            return .int(-1 - Int64(arg))

        case 2:
            let len = try readLength(data, offset: &offset, ai: ai)
            try ensureAvailable(data, offset: offset, count: len)
            let slice = Data(data[offset..<(offset + len)])
            offset += len
            return .bytes(slice)

        case 3:
            let len = try readLength(data, offset: &offset, ai: ai)
            try ensureAvailable(data, offset: offset, count: len)
            let slice = Array(data[offset..<(offset + len)])
            offset += len
            // Strict UTF-8 validation (no replacement characters permitted)
            guard let text = decodeStrictUtf8(slice) else {
                throw CborFormatError.invalidData("Invalid UTF-8 in CBOR text string.")
            }
            return .text(text)

        case 4:
            let count = try readLength(data, offset: &offset, ai: ai)
            if count > data.count - offset {
                throw CborFormatError.invalidData("CBOR array count exceeds remaining input bytes.")
            }
            var items: [CborValue] = []
            items.reserveCapacity(count)
            for _ in 0..<count {
                items.append(try readValue(data, offset: &offset, depth: depth + 1))
            }
            return .array(items)

        case 5:
            let count = try readLength(data, offset: &offset, ai: ai)
            if count > (data.count - offset) / 2 {
                throw CborFormatError.invalidData("CBOR map count exceeds remaining input bytes.")
            }
            var map: [UInt64: CborValue] = [:]
            map.reserveCapacity(count)
            for _ in 0..<count {
                let keyVal = try readValue(data, offset: &offset, depth: depth + 1)
                guard case .uint(let key) = keyVal else {
                    throw CborFormatError.invalidData("tessel-wire/1 maps require unsigned integer keys.")
                }
                let entryVal = try readValue(data, offset: &offset, depth: depth + 1)
                if map[key] != nil {
                    throw CborFormatError.invalidData("Duplicate CBOR map key \(key).")
                }
                map[key] = entryVal
            }
            return .intMap(map)

        case 7:
            switch ai {
            case 20: return .bool(false)
            case 21: return .bool(true)
            case 22: return .null
            case 25:
                try ensureAvailable(data, offset: offset, count: 2)
                let bits = (UInt16(data[offset]) << 8) | UInt16(data[offset + 1])
                offset += 2
                let d = decodeHalf(bits)
                guard d.isFinite else {
                    throw CborFormatError.invalidData("Non-finite float16 is not permitted.")
                }
                return .float64(d == 0.0 ? 0.0 : d)
            case 26:
                try ensureAvailable(data, offset: offset, count: 4)
                let bits = (UInt32(data[offset]) << 24)
                    | (UInt32(data[offset + 1]) << 16)
                    | (UInt32(data[offset + 2]) << 8)
                    | UInt32(data[offset + 3])
                offset += 4
                let d = Double(Float(bitPattern: bits))
                guard d.isFinite else {
                    throw CborFormatError.invalidData("Non-finite float32 is not permitted.")
                }
                return .float64(d == 0.0 ? 0.0 : d)
            case 27:
                try ensureAvailable(data, offset: offset, count: 8)
                var bits: UInt64 = 0
                for i in 0..<8 {
                    bits = (bits << 8) | UInt64(data[offset + i])
                }
                offset += 8
                let d = Double(bitPattern: bits)
                guard d.isFinite else {
                    throw CborFormatError.invalidData("Non-finite float64 is not permitted.")
                }
                return .float64(d == 0.0 ? 0.0 : d)
            default:
                throw CborFormatError.invalidData("Unsupported CBOR simple/float value ai=\(ai).")
            }

        default:
            throw CborFormatError.invalidData("Unsupported CBOR major type \(majorType).")
        }
    }

    private static func readArgument(_ data: [UInt8], offset: inout Int, ai: UInt8) throws -> UInt64 {
        if ai < 24 { return UInt64(ai) }
        switch ai {
        case 24:
            try ensureAvailable(data, offset: offset, count: 1)
            let v = UInt64(data[offset])
            offset += 1
            return v
        case 25:
            try ensureAvailable(data, offset: offset, count: 2)
            let v = (UInt64(data[offset]) << 8) | UInt64(data[offset + 1])
            offset += 2
            return v
        case 26:
            try ensureAvailable(data, offset: offset, count: 4)
            let v = (UInt64(data[offset]) << 24)
                | (UInt64(data[offset + 1]) << 16)
                | (UInt64(data[offset + 2]) << 8)
                | UInt64(data[offset + 3])
            offset += 4
            return v
        case 27:
            try ensureAvailable(data, offset: offset, count: 8)
            var v: UInt64 = 0
            for i in 0..<8 {
                v = (v << 8) | UInt64(data[offset + i])
            }
            offset += 8
            return v
        default:
            throw CborFormatError.invalidData("Invalid CBOR argument info \(ai).")
        }
    }

    private static func readLength(_ data: [UInt8], offset: inout Int, ai: UInt8) throws -> Int {
        let raw = try readArgument(data, offset: &offset, ai: ai)
        if raw > UInt64(Int32.max) {
            throw CborFormatError.invalidData("CBOR length \(raw) exceeds Int32.max.")
        }
        return Int(raw)
    }

    private static func ensureAvailable(_ data: [UInt8], offset: Int, count: Int) throws {
        if count < 0 || offset + count > data.count {
            throw CborFormatError.invalidData("Truncated CBOR input.")
        }
    }

    private static func decodeStrictUtf8(_ bytes: [UInt8]) -> String? {
        var decoder = UTF8()
        var iterator = bytes.makeIterator()
        var scalars: [UnicodeScalar] = []
        scalars.reserveCapacity(bytes.count)
        while true {
            switch decoder.decode(&iterator) {
            case .scalarValue(let scalar):
                scalars.append(scalar)
            case .emptyInput:
                return String(String.UnicodeScalarView(scalars))
            case .error:
                return nil
            }
        }
    }

    private static func decodeHalf(_ bits: UInt16) -> Double {
        let sign = (bits & 0x8000) != 0 ? -1.0 : 1.0
        let exp = Int((bits >> 10) & 0x1F)
        let mant = Int(bits & 0x03FF)
        if exp == 0 {
            return sign * scalbn(Double(mant), -24)
        } else if exp == 31 {
            return mant == 0 ? sign * Double.infinity : Double.nan
        } else {
            return sign * scalbn(Double(mant + 1024), exp - 25)
        }
    }
}
