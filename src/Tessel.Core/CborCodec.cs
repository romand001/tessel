using System.Buffers.Binary;
using System.Text;

namespace Tessel.Core;

/// <summary>
/// Exception thrown when a CBOR or tessel-wire/1 payload is malformed, truncated, or violates canonical limits.
/// </summary>
public sealed class CborFormatException : Exception
{
    public CborFormatException(string message) : base(message) { }
}

/// <summary>
/// Kind discriminator for values handled by the zero-dependency canonical CBOR codec.
/// </summary>
public enum CborValueKind
{
    Null,
    Bool,
    Int,
    UInt,
    Float64,
    Bytes,
    Text,
    Array,
    IntMap
}

/// <summary>
/// Immutable RFC 8949 CBOR value supporting the canonical tessel-wire/1 data model.
/// </summary>
public sealed class CborValue
{
    public static readonly CborValue NullValue = new(CborValueKind.Null);
    public static readonly CborValue TrueValue = new(CborValueKind.Bool, boolVal: true);
    public static readonly CborValue FalseValue = new(CborValueKind.Bool, boolVal: false);

    private readonly bool _boolVal;
    private readonly long _intVal;
    private readonly ulong _uintVal;
    private readonly double _floatVal;
    private readonly byte[]? _bytesVal;
    private readonly string? _textVal;
    private readonly IReadOnlyList<CborValue>? _arrayVal;
    private readonly IReadOnlyDictionary<ulong, CborValue>? _mapVal;

    private CborValue(
        CborValueKind kind,
        bool boolVal = false,
        long intVal = 0,
        ulong uintVal = 0,
        double floatVal = 0,
        byte[]? bytesVal = null,
        string? textVal = null,
        IReadOnlyList<CborValue>? arrayVal = null,
        IReadOnlyDictionary<ulong, CborValue>? mapVal = null)
    {
        Kind = kind;
        _boolVal = boolVal;
        _intVal = intVal;
        _uintVal = uintVal;
        _floatVal = floatVal;
        _bytesVal = bytesVal;
        _textVal = textVal;
        _arrayVal = arrayVal;
        _mapVal = mapVal;
    }

    public CborValueKind Kind { get; }

    public static CborValue FromBool(bool value) => value ? TrueValue : FalseValue;
    public static CborValue FromInt(long value) => value >= 0
        ? new CborValue(CborValueKind.UInt, uintVal: (ulong)value)
        : new CborValue(CborValueKind.Int, intVal: value);
    public static CborValue FromUInt(ulong value) => new(CborValueKind.UInt, uintVal: value);
    public static CborValue FromFloat64(double value) => new(CborValueKind.Float64, floatVal: value == 0.0 ? 0.0 : value);
    public static CborValue FromBytes(byte[] value) => new(CborValueKind.Bytes, bytesVal: value ?? throw new ArgumentNullException(nameof(value)));
    public static CborValue FromText(string value) => new(CborValueKind.Text, textVal: value ?? throw new ArgumentNullException(nameof(value)));
    public static CborValue FromArray(IReadOnlyList<CborValue> items) => new(CborValueKind.Array, arrayVal: items ?? throw new ArgumentNullException(nameof(items)));
    public static CborValue FromIntMap(IReadOnlyDictionary<ulong, CborValue> entries) => new(CborValueKind.IntMap, mapVal: entries ?? throw new ArgumentNullException(nameof(entries)));

    public static CborValue FromNullableDouble(double? value) =>
        value is double d && double.IsFinite(d) ? FromFloat64(d) : NullValue;

    public static CborValue FromNullableString(string? value) =>
        value is not null ? FromText(value) : NullValue;

    public static CborValue FromNullableInt(long? value) =>
        value is long v ? FromInt(v) : NullValue;

    public static CborValue FromNullableBool(bool? value) =>
        value is bool b ? FromBool(b) : NullValue;

    public bool AsBool() => Kind == CborValueKind.Bool
        ? _boolVal
        : throw new CborFormatException($"Expected CBOR bool, got {Kind}.");

    public long AsInt64() => Kind switch
    {
        CborValueKind.Int => _intVal,
        CborValueKind.UInt when _uintVal <= long.MaxValue => (long)_uintVal,
        _ => throw new CborFormatException($"Expected CBOR int64, got {Kind}.")
    };

    public ulong AsUInt64() => Kind switch
    {
        CborValueKind.UInt => _uintVal,
        CborValueKind.Int when _intVal >= 0 => (ulong)_intVal,
        _ => throw new CborFormatException($"Expected CBOR uint64, got {Kind}.")
    };

    public int AsInt32()
    {
        long v = AsInt64();
        if (v < int.MinValue || v > int.MaxValue)
        {
            throw new CborFormatException($"CBOR integer {v} out of Int32 range.");
        }
        return (int)v;
    }

    public double AsDouble() => Kind switch
    {
        CborValueKind.Float64 => _floatVal,
        CborValueKind.UInt => _uintVal,
        CborValueKind.Int => _intVal,
        _ => throw new CborFormatException($"Expected CBOR number, got {Kind}.")
    };

    public double? AsNullableDouble() => Kind == CborValueKind.Null ? null : AsDouble();
    public long? AsNullableInt64() => Kind == CborValueKind.Null ? null : AsInt64();
    public int? AsNullableInt32() => Kind == CborValueKind.Null ? null : AsInt32();
    public bool? AsNullableBool() => Kind == CborValueKind.Null ? null : AsBool();
    public string? AsNullableText() => Kind == CborValueKind.Null ? null : AsText();

    public byte[] AsBytes() => Kind == CborValueKind.Bytes && _bytesVal is not null
        ? _bytesVal
        : throw new CborFormatException($"Expected CBOR bytes, got {Kind}.");

    public string AsText() => Kind == CborValueKind.Text && _textVal is not null
        ? _textVal
        : throw new CborFormatException($"Expected CBOR text, got {Kind}.");

    public IReadOnlyList<CborValue> AsArray() => Kind == CborValueKind.Array && _arrayVal is not null
        ? _arrayVal
        : throw new CborFormatException($"Expected CBOR array, got {Kind}.");

    public IReadOnlyDictionary<ulong, CborValue> AsIntMap() => Kind == CborValueKind.IntMap && _mapVal is not null
        ? _mapVal
        : throw new CborFormatException($"Expected CBOR integer map, got {Kind}.");
}

/// <summary>
/// Zero-dependency RFC 8949 canonical CBOR encoder and decoder enforcing deterministic float64 encoding,
/// minimal-length integer encoding, strictly ascending unsigned integer map keys, strict UTF-8 validation,
/// bounded nesting depth, and zero trailing bytes.
/// </summary>
public static class CborCodec
{
    public const int MaxNestingDepth = 16;

    private static readonly UTF8Encoding StrictUtf8 = new(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true);

    /// <summary>
    /// Encodes a <see cref="CborValue"/> to canonical RFC 8949 CBOR bytes.
    /// </summary>
    public static byte[] Encode(CborValue value)
    {
        ArgumentNullException.ThrowIfNull(value);
        using var ms = new MemoryStream(256);
        WriteValue(ms, value, depth: 0);
        return ms.ToArray();
    }

    /// <summary>
    /// Decodes a canonical CBOR root value, rejecting truncated payloads, excessive nesting,
    /// invalid UTF-8, or trailing bytes.
    /// </summary>
    public static CborValue Decode(ReadOnlySpan<byte> data)
    {
        if (data.IsEmpty)
        {
            throw new CborFormatException("Empty CBOR payload.");
        }

        int offset = 0;
        CborValue value = ReadValue(data, ref offset, depth: 0);
        if (offset != data.Length)
        {
            throw new CborFormatException($"Unexpected {data.Length - offset} trailing byte(s) after CBOR value.");
        }

        return value;
    }

    private static void WriteValue(MemoryStream ms, CborValue value, int depth)
    {
        if (depth > MaxNestingDepth)
        {
            throw new CborFormatException($"CBOR nesting depth exceeds limit of {MaxNestingDepth}.");
        }

        switch (value.Kind)
        {
            case CborValueKind.Null:
                ms.WriteByte(0xF6);
                break;

            case CborValueKind.Bool:
                ms.WriteByte(value.AsBool() ? (byte)0xF5 : (byte)0xF4);
                break;

            case CborValueKind.UInt:
                WriteTypeAndArg(ms, majorType: 0, value.AsUInt64());
                break;

            case CborValueKind.Int:
            {
                long v = value.AsInt64();
                if (v >= 0)
                {
                    WriteTypeAndArg(ms, majorType: 0, (ulong)v);
                }
                else
                {
                    // Safe even for Int64.MinValue: -(v + 1) cannot overflow Int64.
                    ulong encoded = (ulong)(-(v + 1));
                    WriteTypeAndArg(ms, majorType: 1, encoded);
                }
                break;
            }

            case CborValueKind.Float64:
            {
                double d = value.AsDouble();
                if (!double.IsFinite(d))
                {
                    throw new CborFormatException("Non-finite float values are not permitted in canonical tessel-wire/1 CBOR.");
                }

                // Normalize -0.0 to +0.0 for deterministic cross-language wire bytes
                double normalized = d == 0.0 ? 0.0 : d;
                ms.WriteByte(0xFB);
                Span<byte> buf = stackalloc byte[8];
                BinaryPrimitives.WriteInt64BigEndian(buf, BitConverter.DoubleToInt64Bits(normalized));
                ms.Write(buf);
                break;
            }

            case CborValueKind.Bytes:
            {
                byte[] bytes = value.AsBytes();
                WriteTypeAndArg(ms, majorType: 2, (ulong)bytes.Length);
                ms.Write(bytes, 0, bytes.Length);
                break;
            }

            case CborValueKind.Text:
            {
                byte[] utf8 = StrictUtf8.GetBytes(value.AsText());
                WriteTypeAndArg(ms, majorType: 3, (ulong)utf8.Length);
                ms.Write(utf8, 0, utf8.Length);
                break;
            }

            case CborValueKind.Array:
            {
                IReadOnlyList<CborValue> items = value.AsArray();
                WriteTypeAndArg(ms, majorType: 4, (ulong)items.Count);
                for (int i = 0; i < items.Count; i++)
                {
                    WriteValue(ms, items[i], depth + 1);
                }
                break;
            }

            case CborValueKind.IntMap:
            {
                IReadOnlyDictionary<ulong, CborValue> map = value.AsIntMap();
                ulong[] keys = new ulong[map.Count];
                int idx = 0;
                foreach (ulong key in map.Keys)
                {
                    keys[idx++] = key;
                }
                Array.Sort(keys);

                WriteTypeAndArg(ms, majorType: 5, (ulong)keys.Length);
                for (int i = 0; i < keys.Length; i++)
                {
                    WriteTypeAndArg(ms, majorType: 0, keys[i]);
                    WriteValue(ms, map[keys[i]], depth + 1);
                }
                break;
            }

            default:
                throw new CborFormatException($"Unsupported CBOR value kind: {value.Kind}.");
        }
    }

    private static void WriteTypeAndArg(MemoryStream ms, byte majorType, ulong arg)
    {
        byte prefix = (byte)(majorType << 5);
        if (arg < 24)
        {
            ms.WriteByte((byte)(prefix | (byte)arg));
        }
        else if (arg <= byte.MaxValue)
        {
            ms.WriteByte((byte)(prefix | 24));
            ms.WriteByte((byte)arg);
        }
        else if (arg <= ushort.MaxValue)
        {
            ms.WriteByte((byte)(prefix | 25));
            Span<byte> buf = stackalloc byte[2];
            BinaryPrimitives.WriteUInt16BigEndian(buf, (ushort)arg);
            ms.Write(buf);
        }
        else if (arg <= uint.MaxValue)
        {
            ms.WriteByte((byte)(prefix | 26));
            Span<byte> buf = stackalloc byte[4];
            BinaryPrimitives.WriteUInt32BigEndian(buf, (uint)arg);
            ms.Write(buf);
        }
        else
        {
            ms.WriteByte((byte)(prefix | 27));
            Span<byte> buf = stackalloc byte[8];
            BinaryPrimitives.WriteUInt64BigEndian(buf, arg);
            ms.Write(buf);
        }
    }

    private static CborValue ReadValue(ReadOnlySpan<byte> data, ref int offset, int depth)
    {
        if (depth > MaxNestingDepth)
        {
            throw new CborFormatException($"CBOR nesting depth exceeds limit of {MaxNestingDepth}.");
        }

        if (offset >= data.Length)
        {
            throw new CborFormatException("Unexpected end of CBOR input.");
        }

        byte initial = data[offset++];
        byte majorType = (byte)(initial >> 5);
        byte ai = (byte)(initial & 0x1F);

        if (ai >= 28)
        {
            throw new CborFormatException($"Unsupported CBOR additional info {ai} (indefinite/reserved).");
        }

        switch (majorType)
        {
            case 0:
            {
                ulong arg = ReadArgument(data, ref offset, ai);
                return CborValue.FromUInt(arg);
            }

            case 1:
            {
                ulong arg = ReadArgument(data, ref offset, ai);
                if (arg > long.MaxValue)
                {
                    throw new CborFormatException($"CBOR negative integer -1 - {arg} overflows Int64.");
                }
                long neg = -1L - (long)arg;
                return CborValue.FromInt(neg);
            }

            case 2:
            {
                int len = ReadLength(data, ref offset, ai);
                EnsureAvailable(data, offset, len);
                byte[] bytes = data.Slice(offset, len).ToArray();
                offset += len;
                return CborValue.FromBytes(bytes);
            }

            case 3:
            {
                int len = ReadLength(data, ref offset, ai);
                EnsureAvailable(data, offset, len);
                ReadOnlySpan<byte> slice = data.Slice(offset, len);
                offset += len;
                try
                {
                    return CborValue.FromText(StrictUtf8.GetString(slice));
                }
                catch (DecoderFallbackException)
                {
                    throw new CborFormatException("Invalid UTF-8 in CBOR text string.");
                }
            }

            case 4:
            {
                int count = ReadLength(data, ref offset, ai);
                // Guard against absurd declared counts before allocating
                if (count > data.Length - offset)
                {
                    throw new CborFormatException("CBOR array count exceeds remaining input bytes.");
                }

                var items = new CborValue[count];
                for (int i = 0; i < count; i++)
                {
                    items[i] = ReadValue(data, ref offset, depth + 1);
                }
                return CborValue.FromArray(items);
            }

            case 5:
            {
                int count = ReadLength(data, ref offset, ai);
                if (count > (data.Length - offset) / 2)
                {
                    throw new CborFormatException("CBOR map count exceeds remaining input bytes.");
                }

                var map = new Dictionary<ulong, CborValue>(count);
                for (int i = 0; i < count; i++)
                {
                    CborValue keyVal = ReadValue(data, ref offset, depth + 1);
                    if (keyVal.Kind != CborValueKind.UInt)
                    {
                        throw new CborFormatException($"tessel-wire/1 maps require unsigned integer keys, got {keyVal.Kind}.");
                    }

                    ulong key = keyVal.AsUInt64();
                    CborValue entryVal = ReadValue(data, ref offset, depth + 1);
                    if (!map.TryAdd(key, entryVal))
                    {
                        throw new CborFormatException($"Duplicate CBOR map key {key}.");
                    }
                }
                return CborValue.FromIntMap(map);
            }

            case 7:
            {
                return ai switch
                {
                    20 => CborValue.FalseValue,
                    21 => CborValue.TrueValue,
                    22 => CborValue.NullValue,
                    25 => ReadFloat16(data, ref offset),
                    26 => ReadFloat32(data, ref offset),
                    27 => ReadFloat64(data, ref offset),
                    _ => throw new CborFormatException($"Unsupported CBOR simple/float value ai={ai}.")
                };
            }

            default:
                throw new CborFormatException($"Unsupported CBOR major type {majorType}.");
        }
    }

    private static CborValue ReadFloat16(ReadOnlySpan<byte> data, ref int offset)
    {
        EnsureAvailable(data, offset, 2);
        ushort bits = BinaryPrimitives.ReadUInt16BigEndian(data.Slice(offset, 2));
        offset += 2;
        Half half = BitConverter.UInt16BitsToHalf(bits);
        double d = (double)half;
        if (!double.IsFinite(d))
        {
            throw new CborFormatException("Non-finite float16 is not permitted.");
        }
        return CborValue.FromFloat64(d);
    }

    private static CborValue ReadFloat32(ReadOnlySpan<byte> data, ref int offset)
    {
        EnsureAvailable(data, offset, 4);
        int bits = BinaryPrimitives.ReadInt32BigEndian(data.Slice(offset, 4));
        offset += 4;
        double d = BitConverter.Int32BitsToSingle(bits);
        if (!double.IsFinite(d))
        {
            throw new CborFormatException("Non-finite float32 is not permitted.");
        }
        return CborValue.FromFloat64(d);
    }

    private static CborValue ReadFloat64(ReadOnlySpan<byte> data, ref int offset)
    {
        EnsureAvailable(data, offset, 8);
        long bits = BinaryPrimitives.ReadInt64BigEndian(data.Slice(offset, 8));
        offset += 8;
        double d = BitConverter.Int64BitsToDouble(bits);
        if (!double.IsFinite(d))
        {
            throw new CborFormatException("Non-finite float64 is not permitted.");
        }
        return CborValue.FromFloat64(d);
    }

    private static ulong ReadArgument(ReadOnlySpan<byte> data, ref int offset, byte ai)
    {
        if (ai < 24)
        {
            return ai;
        }

        switch (ai)
        {
            case 24:
                EnsureAvailable(data, offset, 1);
                return data[offset++];
            case 25:
                EnsureAvailable(data, offset, 2);
                ushort u16 = BinaryPrimitives.ReadUInt16BigEndian(data.Slice(offset, 2));
                offset += 2;
                return u16;
            case 26:
                EnsureAvailable(data, offset, 4);
                uint u32 = BinaryPrimitives.ReadUInt32BigEndian(data.Slice(offset, 4));
                offset += 4;
                return u32;
            case 27:
                EnsureAvailable(data, offset, 8);
                ulong u64 = BinaryPrimitives.ReadUInt64BigEndian(data.Slice(offset, 8));
                offset += 8;
                return u64;
            default:
                throw new CborFormatException($"Invalid CBOR argument info {ai}.");
        }
    }

    private static int ReadLength(ReadOnlySpan<byte> data, ref int offset, byte ai)
    {
        ulong raw = ReadArgument(data, ref offset, ai);
        if (raw > int.MaxValue)
        {
            throw new CborFormatException($"CBOR length {raw} exceeds Int32.MaxValue.");
        }
        return (int)raw;
    }

    private static void EnsureAvailable(ReadOnlySpan<byte> data, int offset, int count)
    {
        if (count < 0 || offset + count > data.Length)
        {
            throw new CborFormatException("Truncated CBOR input.");
        }
    }
}
