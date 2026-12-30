using System.Buffers.Binary;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Tessel.Core;

/// <summary>
/// Constants for the strictly local, strictly read-only Windows Named Pipe sensor protocol
/// connecting unprivileged <c>Tessel.App</c> to elevated <c>TesselSensorService</c>.
/// </summary>
public static class SensorPipeConstants
{
    public const string DefaultPipeName = "TesselLocalSensors";
    public const string ServiceName = "TesselSensorService";
    public const string ServiceDisplayName = "Tessel Hardware Sensor Service";
    public const int ProtocolVersion = 1;
    public const int MaxRequestBytes = 4 * 1024;
    public const int MaxResponseBytes = 256 * 1024;

    public const string OpPing = "ping";
    public const string OpSample = "sample";

    public const string ErrorUnsupportedCommand = "UnsupportedCommand";
    public const string ErrorUnsupportedVersion = "UnsupportedVersion";
    public const string ErrorInvalidFrame = "InvalidFrame";
}

/// <summary>
/// Serializable storage drive temperature item transferred over <c>TesselLocalSensors</c>.
/// </summary>
public sealed record SensorPipeStorageTempDto(string Name, string Identifier, double TemperatureC);

/// <summary>
/// Serializable mirror of <c>LibreHardwareSnapshot</c> transferred over <c>TesselLocalSensors</c>.
/// </summary>
public sealed record SensorPipeSnapshotDto(
    bool HasHardwareSensors,
    string? CpuName,
    double? CpuPackageTempC,
    double? CpuPackagePowerWatts,
    double? CpuClockMHz,
    double? CpuLoadPercent,
    double?[] CpuCoreClocksMHz,
    double?[] CpuCoreTempsC,
    double?[] CpuCorePowersWatts,
    string? GpuName,
    double? GpuUtilizationPercent,
    double? GpuCoreClockMHz,
    double? GpuTempC,
    double? GpuHotspotTempC,
    double? GpuPowerWatts,
    double? GpuVramUsedMB,
    double? GpuVramTotalMB,
    double? GpuSharedMemoryUsedMB,
    SensorPipeStorageTempDto[] StorageTemperatures,
    FanReading[] Fans,
    TemperatureReading[] Temperatures,
    BatteryTelemetry? Battery);

/// <summary>
/// Client request frame sent over <c>TesselLocalSensors</c>.
/// </summary>
public sealed record SensorPipeRequest(
    [property: JsonPropertyName("v")] int Version,
    [property: JsonPropertyName("op")] string Op);

/// <summary>
/// Server response frame returned by <c>TesselSensorService</c>.
/// </summary>
public sealed record SensorPipeResponse(
    [property: JsonPropertyName("v")] int Version,
    [property: JsonPropertyName("ok")] bool Ok,
    [property: JsonPropertyName("ready")] bool Ready,
    [property: JsonPropertyName("serviceVersion")] string? ServiceVersion = null,
    [property: JsonPropertyName("error")] string? Error = null,
    [property: JsonPropertyName("snapshot")] SensorPipeSnapshotDto? Snapshot = null);

/// <summary>
/// Source-generated System.Text.Json serialization context for zero-reflection Named Pipe frames.
/// </summary>
[JsonSourceGenerationOptions(
    PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase,
    DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
    WriteIndented = false)]
[JsonSerializable(typeof(SensorPipeRequest))]
[JsonSerializable(typeof(SensorPipeResponse))]
[JsonSerializable(typeof(SensorPipeSnapshotDto))]
[JsonSerializable(typeof(SensorPipeStorageTempDto))]
[JsonSerializable(typeof(FanReading))]
[JsonSerializable(typeof(TemperatureReading))]
[JsonSerializable(typeof(BatteryTelemetry))]
public sealed partial class SensorPipeJsonContext : JsonSerializerContext
{
}

/// <summary>
/// Validates strictly read-only <see cref="SensorPipeRequest"/> payloads and produces length-prefixed frames.
/// </summary>
public static class SensorPipeProtocol
{
    /// <summary>
    /// Parses and validates a raw UTF-8 JSON request payload, rejecting unknown commands or protocol versions.
    /// </summary>
    public static bool TryValidateRequest(
        ReadOnlySpan<byte> payload,
        out SensorPipeRequest? request,
        out string errorCode)
    {
        request = null;
        if (payload.IsEmpty || payload.Length > SensorPipeConstants.MaxRequestBytes)
        {
            errorCode = SensorPipeConstants.ErrorInvalidFrame;
            return false;
        }

        SensorPipeRequest? parsed;
        try
        {
            parsed = JsonSerializer.Deserialize(payload, SensorPipeJsonContext.Default.SensorPipeRequest);
        }
        catch
        {
            errorCode = SensorPipeConstants.ErrorInvalidFrame;
            return false;
        }

        if (parsed is null)
        {
            errorCode = SensorPipeConstants.ErrorInvalidFrame;
            return false;
        }

        if (parsed.Version != SensorPipeConstants.ProtocolVersion)
        {
            errorCode = SensorPipeConstants.ErrorUnsupportedVersion;
            return false;
        }

        if (!string.Equals(parsed.Op, SensorPipeConstants.OpPing, StringComparison.Ordinal) &&
            !string.Equals(parsed.Op, SensorPipeConstants.OpSample, StringComparison.Ordinal))
        {
            errorCode = SensorPipeConstants.ErrorUnsupportedCommand;
            return false;
        }

        request = parsed;
        errorCode = string.Empty;
        return true;
    }

    public static byte[] SerializeRequest(SensorPipeRequest request) =>
        JsonSerializer.SerializeToUtf8Bytes(request, SensorPipeJsonContext.Default.SensorPipeRequest);

    public static byte[] SerializeResponse(SensorPipeResponse response) =>
        JsonSerializer.SerializeToUtf8Bytes(response, SensorPipeJsonContext.Default.SensorPipeResponse);

    public static SensorPipeResponse? DeserializeResponse(ReadOnlySpan<byte> payload)
    {
        if (payload.IsEmpty || payload.Length > SensorPipeConstants.MaxResponseBytes)
        {
            return null;
        }

        try
        {
            return JsonSerializer.Deserialize(payload, SensorPipeJsonContext.Default.SensorPipeResponse);
        }
        catch
        {
            return null;
        }
    }

    /// <summary>
    /// Writes a 4-byte little-endian length prefix followed by the UTF-8 payload bytes.
    /// </summary>
    public static async Task WriteFrameAsync(
        Stream stream,
        ReadOnlyMemory<byte> payload,
        int maxBytes,
        CancellationToken ct = default)
    {
        if (payload.Length <= 0 || payload.Length > maxBytes)
        {
            throw new InvalidOperationException($"Pipe frame length {payload.Length} exceeds bounds (1..{maxBytes}).");
        }

        byte[] header = new byte[4];
        BinaryPrimitives.WriteInt32LittleEndian(header, payload.Length);
        await stream.WriteAsync(header, ct).ConfigureAwait(false);
        await stream.WriteAsync(payload, ct).ConfigureAwait(false);
        await stream.FlushAsync(ct).ConfigureAwait(false);
    }

    /// <summary>
    /// Reads a 4-byte little-endian length-prefixed payload, returning <see langword="null"/> on EOF or invalid length.
    /// </summary>
    public static async Task<(byte[]? Payload, bool Oversized)> ReadFrameAsync(
        Stream stream,
        int maxBytes,
        CancellationToken ct = default)
    {
        byte[] header = new byte[4];
        int headerRead = await ReadExactAsync(stream, header, ct).ConfigureAwait(false);
        if (headerRead == 0)
        {
            return (null, false);
        }

        if (headerRead < 4)
        {
            return (null, true);
        }

        int length = BinaryPrimitives.ReadInt32LittleEndian(header);
        if (length <= 0 || length > maxBytes)
        {
            return (null, true);
        }

        byte[] payload = new byte[length];
        int bodyRead = await ReadExactAsync(stream, payload, ct).ConfigureAwait(false);
        if (bodyRead < length)
        {
            return (null, true);
        }

        return (payload, false);
    }

    private static async Task<int> ReadExactAsync(Stream stream, byte[] buffer, CancellationToken ct)
    {
        int offset = 0;
        while (offset < buffer.Length)
        {
            int n = await stream.ReadAsync(buffer.AsMemory(offset), ct).ConfigureAwait(false);
            if (n == 0)
            {
                return offset;
            }
            offset += n;
        }
        return offset;
    }
}
