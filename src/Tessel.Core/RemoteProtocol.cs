using System.Buffers.Binary;
using System.Globalization;
using System.Security.Cryptography;

namespace Tessel.Core;

/// <summary>
/// Canonical constants for the tessel-wire/1 remote telemetry protocol.
/// </summary>
public static class TesselWireConstants
{
    public const int DefaultPort = 7483;
    public const int ProtocolVersion = 1;
    public const int FrameHeaderBytes = 5;
    public const int MaxFramePayloadBytes = 4 * 1024 * 1024;
    public const string MdnsServiceType = "_tessel._tcp";
    public const string MdnsFullServiceName = "_tessel._tcp.local.";
}

/// <summary>
/// Wire message type codes carried in byte 4 of every tessel-wire/1 frame.
/// </summary>
public enum WireMessageType : byte
{
    ClientHello = 0x01,
    ServerManifest = 0x02,
    SetCadence = 0x03,
    TelemetryTick = 0x04,
    ProcessSubscribe = 0x05,
    ProcessUnsubscribe = 0x06,
    ProcessListTick = 0x07,
    SingleProcessTick = 0x08,
    Ping = 0x09,
    Pong = 0x0A,
    Error = 0x7F
}

/// <summary>
/// Structured protocol error codes returned by an agent in Error (0x7F) frames.
/// </summary>
public enum WireErrorCode : uint
{
    AuthFailed = 1,
    UnsupportedVersion = 2,
    BadFrame = 3,
    RateLimited = 4,
    Internal = 5
}

/// <summary>
/// Demand-driven read-only process streaming mode requested in ProcessSubscribe (0x05).
/// </summary>
public enum ProcessSubscriptionMode : uint
{
    All = 1,
    Single = 2
}

/// <summary>
/// Decoded 5-byte wire frame header.
/// </summary>
public readonly record struct WireFrameHeader(WireMessageType MessageType, int PayloadLength);

/// <summary>
/// ClientHello (0x01): sent by Tessel host immediately after TLS leaf fingerprint verification.
/// </summary>
public sealed record ClientHelloMessage(
    int ProtocolVersion,
    string Token,
    string ClientName,
    int IntervalMs);

/// <summary>
/// ServerManifest (0x02): static hardware and host metadata sent once on connect or topology change.
/// </summary>
public sealed record ServerManifestMessage(
    int ProtocolVersion,
    string AgentId,
    string Hostname,
    string OsKind,
    string OsVersion,
    string Arch,
    string AgentVersion,
    string CpuName,
    int PhysicalCoreCount,
    int LogicalThreadCount,
    IReadOnlyList<string> PhysicalCoreLabels,
    IReadOnlyList<string> LogicalThreadLabels,
    string GpuName,
    double? GpuVramTotalMB,
    double MemoryTotalGB,
    IReadOnlyList<string> DriveNames,
    IReadOnlyList<string> FanNames,
    string? NpuName,
    bool HasBattery,
    bool IsElevated,
    bool HasHardwareSensors)
{
    /// <summary>
    /// Builds a static ServerManifest from an initial live telemetry snapshot and host identity.
    /// </summary>
    public static ServerManifestMessage FromSnapshot(
        string agentId,
        string hostname,
        string osKind,
        string osVersion,
        string arch,
        string agentVersion,
        SystemTelemetrySnapshot snapshot)
    {
        return new ServerManifestMessage(
            ProtocolVersion: TesselWireConstants.ProtocolVersion,
            AgentId: agentId,
            Hostname: hostname,
            OsKind: osKind,
            OsVersion: osVersion,
            Arch: arch,
            AgentVersion: agentVersion,
            CpuName: snapshot.Cpu.Name,
            PhysicalCoreCount: snapshot.Cpu.PhysicalCoreCount,
            LogicalThreadCount: snapshot.Cpu.LogicalThreadCount,
            PhysicalCoreLabels: snapshot.Cpu.PhysicalCores.Select(c => c.Label).ToArray(),
            LogicalThreadLabels: snapshot.Cpu.LogicalThreads.Select(c => c.Label).ToArray(),
            GpuName: snapshot.Gpu.Name,
            GpuVramTotalMB: snapshot.Gpu.VramTotalMB,
            MemoryTotalGB: snapshot.Memory.TotalGB,
            DriveNames: snapshot.Storage.Drives.Select(d => d.Name).ToArray(),
            FanNames: snapshot.PowerCooling.Fans.Select(f => f.Name).ToArray(),
            NpuName: snapshot.Npu.Name,
            HasBattery: snapshot.PowerCooling.Battery.IsPresent,
            IsElevated: snapshot.IsElevated,
            HasHardwareSensors: snapshot.HasHardwareSensors);
    }
}

/// <summary>
/// SetCadence (0x03): runtime sampling interval update (500 / 1000 / 2000 ms).
/// </summary>
public sealed record SetCadenceMessage(int IntervalMs);

/// <summary>
/// Compact per-core numeric sample transmitted inside TelemetryTick (0x04).
/// </summary>
public sealed record WireCoreMetrics(
    double LoadPercent,
    double? ClockMHz,
    double? TemperatureC,
    double? PowerWatts);

/// <summary>
/// Compact GPU numeric metrics transmitted inside TelemetryTick (0x04).
/// </summary>
public sealed record WireGpuMetrics(
    double? UtilizationPercent,
    double? CoreClockMHz,
    double? TemperatureC,
    double? HotspotTempC,
    double? PowerWatts,
    double? VramUsedMB,
    double? SharedMemoryUsedMB,
    bool IsSharedPackagePower);

/// <summary>
/// Compact memory metrics transmitted inside TelemetryTick (0x04).
/// </summary>
public sealed record WireMemoryMetrics(
    double UsedGB,
    double AvailableGB,
    double? CommittedGB,
    double? CommitLimitGB,
    double? CachedGB,
    double UsedPercent);

/// <summary>
/// Compact drive metrics transmitted inside TelemetryTick (0x04).
/// </summary>
public sealed record WireDriveMetrics(
    double? TemperatureC,
    double? ReadBytesPerSec,
    double? WriteBytesPerSec,
    double? ActivePercent);

/// <summary>
/// Compact power/cooling/battery metrics transmitted inside TelemetryTick (0x04).
/// </summary>
public sealed record WirePowerMetrics(
    double? CpuPowerWatts,
    double? GpuPowerWatts,
    double? TotalSystemWatts,
    IReadOnlyList<double> FanRpms,
    BatteryTelemetry Battery);

/// <summary>
/// Compact storage metrics transmitted inside TelemetryTick (0x04).
/// </summary>
public sealed record WireStorageMetrics(
    double TotalReadBytesPerSec,
    double TotalWriteBytesPerSec,
    double? MaxActivePercent,
    IReadOnlyList<WireDriveMetrics> Drives);

/// <summary>
/// Compact NPU availability and utilization transmitted inside TelemetryTick (0x04).
/// </summary>
public sealed record WireNpuMetrics(bool IsAvailable, double? UtilizationPercent);

/// <summary>
/// TelemetryTick (0x04): compact numeric-only dynamic hardware telemetry tick.
/// </summary>
public sealed record TelemetryTickMessage(
    long TimestampUnixMs,
    double UptimeSeconds,
    int ProcessCount,
    int ThreadCount,
    double CpuTotalLoadPercent,
    double? CpuClockMHz,
    double? CpuPackageTempC,
    double? CpuPowerWatts,
    IReadOnlyList<WireCoreMetrics> PhysicalCoreMetrics,
    IReadOnlyList<WireCoreMetrics> LogicalThreadMetrics,
    WireGpuMetrics Gpu,
    WireMemoryMetrics Memory,
    IReadOnlyList<TemperatureReading> Temperatures,
    WirePowerMetrics Power,
    WireStorageMetrics Storage,
    NetworkTelemetry Network,
    WireNpuMetrics Npu)
{
    /// <summary>
    /// Extracts a compact TelemetryTick from a full live <see cref="SystemTelemetrySnapshot"/>.
    /// </summary>
    public static TelemetryTickMessage FromSnapshot(SystemTelemetrySnapshot snapshot)
    {
        return new TelemetryTickMessage(
            TimestampUnixMs: snapshot.TimestampUtc.ToUnixTimeMilliseconds(),
            UptimeSeconds: Math.Max(0.0, snapshot.Uptime.TotalSeconds),
            ProcessCount: snapshot.ProcessCount,
            ThreadCount: snapshot.ThreadCount,
            CpuTotalLoadPercent: snapshot.Cpu.TotalLoadPercent,
            CpuClockMHz: snapshot.Cpu.ClockMHz,
            CpuPackageTempC: snapshot.Cpu.PackageTempC,
            CpuPowerWatts: snapshot.Cpu.PowerWatts,
            PhysicalCoreMetrics: snapshot.Cpu.PhysicalCores
                .Select(c => new WireCoreMetrics(c.LoadPercent, c.ClockMHz, c.TemperatureC, c.PowerWatts))
                .ToArray(),
            LogicalThreadMetrics: snapshot.Cpu.LogicalThreads
                .Select(c => new WireCoreMetrics(c.LoadPercent, c.ClockMHz, c.TemperatureC, c.PowerWatts))
                .ToArray(),
            Gpu: new WireGpuMetrics(
                snapshot.Gpu.UtilizationPercent,
                snapshot.Gpu.CoreClockMHz,
                snapshot.Gpu.TemperatureC,
                snapshot.Gpu.HotspotTempC,
                snapshot.Gpu.PowerWatts,
                snapshot.Gpu.VramUsedMB,
                snapshot.Gpu.SharedMemoryUsedMB,
                snapshot.Gpu.IsSharedPackagePower),
            Memory: new WireMemoryMetrics(
                snapshot.Memory.UsedGB,
                snapshot.Memory.AvailableGB,
                snapshot.Memory.CommittedGB,
                snapshot.Memory.CommitLimitGB,
                snapshot.Memory.CachedGB,
                snapshot.Memory.UsedPercent),
            Temperatures: snapshot.Temperatures,
            Power: new WirePowerMetrics(
                snapshot.PowerCooling.CpuPowerWatts,
                snapshot.PowerCooling.GpuPowerWatts,
                snapshot.PowerCooling.TotalSystemWatts,
                snapshot.PowerCooling.Fans.Select(f => f.Rpm).ToArray(),
                snapshot.PowerCooling.Battery),
            Storage: new WireStorageMetrics(
                snapshot.Storage.TotalReadBytesPerSec,
                snapshot.Storage.TotalWriteBytesPerSec,
                snapshot.Storage.MaxActivePercent,
                snapshot.Storage.Drives
                    .Select(d => new WireDriveMetrics(d.TemperatureC, d.ReadBytesPerSec, d.WriteBytesPerSec, d.ActivePercent))
                    .ToArray()),
            Network: snapshot.Network,
            Npu: new WireNpuMetrics(snapshot.Npu.IsAvailable, snapshot.Npu.UtilizationPercent));
    }
}

/// <summary>
/// ProcessSubscribe (0x05): enables read-only process telemetry streaming (All or Single PID).
/// </summary>
public sealed record ProcessSubscribeMessage(ProcessSubscriptionMode Mode, int? Pid = null);

/// <summary>
/// ProcessUnsubscribe (0x06): stops process telemetry streaming on the agent immediately.
/// </summary>
public sealed record ProcessUnsubscribeMessage;

/// <summary>
/// ProcessListTick (0x07): full process list snapshot streamed while Process Picker is open.
/// </summary>
public sealed record ProcessListTickMessage(
    long TimestampUnixMs,
    IReadOnlyList<ProcessMetricsSnapshot> Processes);

/// <summary>
/// SingleProcessTick (0x08): single-PID snapshot streamed while Process Detail modal is open.
/// </summary>
public sealed record SingleProcessTickMessage(
    long TimestampUnixMs,
    ProcessMetricsSnapshot? Process);

/// <summary>
/// Ping (0x09): latency and keepalive probe.
/// </summary>
public sealed record PingMessage(ulong Seq, long SentUnixMs);

/// <summary>
/// Pong (0x0A): response echoing Ping sequence and timestamp.
/// </summary>
public sealed record PongMessage(ulong Seq, long SentUnixMs);

/// <summary>
/// Error (0x7F): structured protocol or authentication error returned by an agent.
/// </summary>
public sealed record WireErrorMessage(WireErrorCode Code, string Message);

/// <summary>
/// Canonical encoder, decoder, and framing utilities for the tessel-wire/1 binary protocol.
/// </summary>
public static class TesselWireCodec
{
    /// <summary>
    /// Wraps a message type and payload bytes into a 5-byte big-endian length-prefixed wire frame.
    /// </summary>
    public static byte[] EncodeFrame(WireMessageType type, byte[] payload)
    {
        ArgumentNullException.ThrowIfNull(payload);
        if (payload.Length > TesselWireConstants.MaxFramePayloadBytes)
        {
            throw new CborFormatException($"Frame payload length {payload.Length} exceeds max {TesselWireConstants.MaxFramePayloadBytes}.");
        }

        byte[] frame = new byte[TesselWireConstants.FrameHeaderBytes + payload.Length];
        BinaryPrimitives.WriteUInt32BigEndian(frame.AsSpan(0, 4), (uint)payload.Length);
        frame[4] = (byte)type;
        Buffer.BlockCopy(payload, 0, frame, TesselWireConstants.FrameHeaderBytes, payload.Length);
        return frame;
    }

    /// <summary>
    /// Parses a 5-byte frame header and enforces the 4 MiB payload length cap.
    /// </summary>
    public static WireFrameHeader DecodeFrameHeader(ReadOnlySpan<byte> header)
    {
        if (header.Length < TesselWireConstants.FrameHeaderBytes)
        {
            throw new CborFormatException("Truncated tessel-wire/1 frame header.");
        }

        uint length = BinaryPrimitives.ReadUInt32BigEndian(header.Slice(0, 4));
        if (length > TesselWireConstants.MaxFramePayloadBytes)
        {
            throw new CborFormatException($"Frame length {length} exceeds maximum allowed {TesselWireConstants.MaxFramePayloadBytes} bytes.");
        }

        byte rawType = header[4];
        return new WireFrameHeader((WireMessageType)rawType, (int)length);
    }

    /// <summary>
    /// Decodes a complete framed byte buffer containing exactly one frame.
    /// </summary>
    public static (WireMessageType MessageType, byte[] Payload) DecodeFrame(ReadOnlySpan<byte> frame)
    {
        WireFrameHeader header = DecodeFrameHeader(frame);
        int expectedTotal = TesselWireConstants.FrameHeaderBytes + header.PayloadLength;
        if (frame.Length != expectedTotal)
        {
            throw new CborFormatException($"Frame byte length {frame.Length} does not match declared length {expectedTotal}.");
        }

        return (header.MessageType, frame.Slice(TesselWireConstants.FrameHeaderBytes, header.PayloadLength).ToArray());
    }

    /// <summary>
    /// Writes a length-prefixed frame asynchronously to a stream and flushes it.
    /// </summary>
    public static async Task WriteFrameAsync(Stream stream, WireMessageType type, byte[] payload, CancellationToken ct = default)
    {
        byte[] frame = EncodeFrame(type, payload);
        await stream.WriteAsync(frame, ct).ConfigureAwait(false);
        await stream.FlushAsync(ct).ConfigureAwait(false);
    }

    /// <summary>
    /// Reads one complete length-prefixed frame asynchronously from a stream, returning null on clean EOF.
    /// </summary>
    public static async Task<(WireMessageType MessageType, byte[] Payload)?> ReadFrameAsync(Stream stream, CancellationToken ct = default)
    {
        byte[] headerBuf = new byte[TesselWireConstants.FrameHeaderBytes];
        int headerRead = await ReadExactOrEofAsync(stream, headerBuf, ct).ConfigureAwait(false);
        if (headerRead == 0)
        {
            return null;
        }

        if (headerRead < TesselWireConstants.FrameHeaderBytes)
        {
            throw new CborFormatException("Connection closed mid-frame header.");
        }

        WireFrameHeader header = DecodeFrameHeader(headerBuf);
        byte[] payload = new byte[header.PayloadLength];
        if (header.PayloadLength > 0)
        {
            int bodyRead = await ReadExactOrEofAsync(stream, payload, ct).ConfigureAwait(false);
            if (bodyRead < header.PayloadLength)
            {
                throw new CborFormatException("Connection closed mid-frame payload.");
            }
        }

        return (header.MessageType, payload);
    }

    private static async Task<int> ReadExactOrEofAsync(Stream stream, byte[] buffer, CancellationToken ct)
    {
        int total = 0;
        while (total < buffer.Length)
        {
            int read = await stream.ReadAsync(buffer.AsMemory(total, buffer.Length - total), ct).ConfigureAwait(false);
            if (read == 0)
            {
                return total;
            }
            total += read;
        }
        return total;
    }

    // ---- Message Encoders ----

    public static byte[] EncodeClientHello(ClientHelloMessage msg) =>
        EncodeFrame(WireMessageType.ClientHello, CborCodec.Encode(CborValue.FromIntMap(new Dictionary<ulong, CborValue>
        {
            [0] = CborValue.FromInt(msg.ProtocolVersion),
            [1] = CborValue.FromText(msg.Token),
            [2] = CborValue.FromText(msg.ClientName),
            [3] = CborValue.FromInt(AppSettings.NormalizeSamplingIntervalMs(msg.IntervalMs))
        })));

    public static byte[] EncodeServerManifest(ServerManifestMessage msg) =>
        EncodeFrame(WireMessageType.ServerManifest, CborCodec.Encode(CborValue.FromIntMap(new Dictionary<ulong, CborValue>
        {
            [0] = CborValue.FromInt(msg.ProtocolVersion),
            [1] = CborValue.FromText(msg.AgentId),
            [2] = CborValue.FromText(msg.Hostname),
            [3] = CborValue.FromText(msg.OsKind),
            [4] = CborValue.FromText(msg.OsVersion),
            [5] = CborValue.FromText(msg.Arch),
            [6] = CborValue.FromText(msg.AgentVersion),
            [7] = CborValue.FromText(msg.CpuName),
            [8] = CborValue.FromInt(msg.PhysicalCoreCount),
            [9] = CborValue.FromInt(msg.LogicalThreadCount),
            [10] = CborValue.FromArray(msg.PhysicalCoreLabels.Select(CborValue.FromText).ToArray()),
            [11] = CborValue.FromArray(msg.LogicalThreadLabels.Select(CborValue.FromText).ToArray()),
            [12] = CborValue.FromText(msg.GpuName),
            [13] = CborValue.FromNullableDouble(msg.GpuVramTotalMB),
            [14] = SafeFloat(msg.MemoryTotalGB),
            [15] = CborValue.FromArray(msg.DriveNames.Select(CborValue.FromText).ToArray()),
            [16] = CborValue.FromArray(msg.FanNames.Select(CborValue.FromText).ToArray()),
            [17] = CborValue.FromNullableString(msg.NpuName),
            [18] = CborValue.FromBool(msg.HasBattery),
            [19] = CborValue.FromBool(msg.IsElevated),
            [20] = CborValue.FromBool(msg.HasHardwareSensors)
        })));

    public static byte[] EncodeSetCadence(SetCadenceMessage msg) =>
        EncodeFrame(WireMessageType.SetCadence, CborCodec.Encode(CborValue.FromIntMap(new Dictionary<ulong, CborValue>
        {
            [0] = CborValue.FromInt(AppSettings.NormalizeSamplingIntervalMs(msg.IntervalMs))
        })));

    public static byte[] EncodeTelemetryTick(TelemetryTickMessage msg)
    {
        var map = new Dictionary<ulong, CborValue>
        {
            [0] = CborValue.FromInt(msg.TimestampUnixMs),
            [1] = SafeFloat(msg.UptimeSeconds),
            [2] = CborValue.FromInt(Math.Max(0, msg.ProcessCount)),
            [3] = CborValue.FromInt(Math.Max(0, msg.ThreadCount)),
            [4] = SafeFloat(msg.CpuTotalLoadPercent),
            [5] = CborValue.FromNullableDouble(msg.CpuClockMHz),
            [6] = CborValue.FromNullableDouble(msg.CpuPackageTempC),
            [7] = CborValue.FromNullableDouble(msg.CpuPowerWatts),
            [8] = CborValue.FromArray(msg.PhysicalCoreMetrics.Select(EncodeCore).ToArray()),
            [9] = CborValue.FromArray(msg.LogicalThreadMetrics.Select(EncodeCore).ToArray()),
            [10] = CborValue.FromArray([
                CborValue.FromNullableDouble(msg.Gpu.UtilizationPercent),
                CborValue.FromNullableDouble(msg.Gpu.CoreClockMHz),
                CborValue.FromNullableDouble(msg.Gpu.TemperatureC),
                CborValue.FromNullableDouble(msg.Gpu.HotspotTempC),
                CborValue.FromNullableDouble(msg.Gpu.PowerWatts),
                CborValue.FromNullableDouble(msg.Gpu.VramUsedMB),
                CborValue.FromNullableDouble(msg.Gpu.SharedMemoryUsedMB),
                CborValue.FromBool(msg.Gpu.IsSharedPackagePower)
            ]),
            [11] = CborValue.FromArray([
                SafeFloat(msg.Memory.UsedGB),
                SafeFloat(msg.Memory.AvailableGB),
                CborValue.FromNullableDouble(msg.Memory.CommittedGB),
                CborValue.FromNullableDouble(msg.Memory.CommitLimitGB),
                CborValue.FromNullableDouble(msg.Memory.CachedGB),
                SafeFloat(msg.Memory.UsedPercent)
            ]),
            [12] = CborValue.FromArray(msg.Temperatures.Select(t => CborValue.FromArray([
                CborValue.FromText(t.Source),
                CborValue.FromText(t.Label),
                SafeFloat(t.TemperatureC)
            ])).ToArray()),
            [13] = CborValue.FromArray([
                CborValue.FromNullableDouble(msg.Power.CpuPowerWatts),
                CborValue.FromNullableDouble(msg.Power.GpuPowerWatts),
                CborValue.FromNullableDouble(msg.Power.TotalSystemWatts),
                CborValue.FromArray(msg.Power.FanRpms.Select(SafeFloat).ToArray()),
                CborValue.FromArray([
                    CborValue.FromBool(msg.Power.Battery.IsPresent),
                    CborValue.FromNullableDouble(msg.Power.Battery.ChargePercent),
                    CborValue.FromNullableDouble(msg.Power.Battery.PowerWatts),
                    CborValue.FromNullableBool(msg.Power.Battery.IsCharging),
                    CborValue.FromNullableString(msg.Power.Battery.StatusText)
                ])
            ]),
            [14] = CborValue.FromArray([
                SafeFloat(msg.Storage.TotalReadBytesPerSec),
                SafeFloat(msg.Storage.TotalWriteBytesPerSec),
                CborValue.FromNullableDouble(msg.Storage.MaxActivePercent),
                CborValue.FromArray(msg.Storage.Drives.Select(d => CborValue.FromArray([
                    CborValue.FromNullableDouble(d.TemperatureC),
                    CborValue.FromNullableDouble(d.ReadBytesPerSec),
                    CborValue.FromNullableDouble(d.WriteBytesPerSec),
                    CborValue.FromNullableDouble(d.ActivePercent)
                ])).ToArray())
            ]),
            [15] = CborValue.FromArray([
                CborValue.FromText(msg.Network.AdapterName),
                SafeFloat(msg.Network.DownloadBytesPerSec),
                SafeFloat(msg.Network.UploadBytesPerSec),
                CborValue.FromNullableString(msg.Network.LinkSpeedText),
                CborValue.FromBool(msg.Network.IsConnected)
            ]),
            [16] = CborValue.FromArray([
                CborValue.FromBool(msg.Npu.IsAvailable),
                CborValue.FromNullableDouble(msg.Npu.UtilizationPercent)
            ])
        };

        return EncodeFrame(WireMessageType.TelemetryTick, CborCodec.Encode(CborValue.FromIntMap(map)));
    }

    public static byte[] EncodeProcessSubscribe(ProcessSubscribeMessage msg)
    {
        var map = new Dictionary<ulong, CborValue>
        {
            [0] = CborValue.FromUInt((ulong)msg.Mode)
        };
        if (msg.Pid.HasValue)
        {
            map[1] = CborValue.FromInt(msg.Pid.Value);
        }
        return EncodeFrame(WireMessageType.ProcessSubscribe, CborCodec.Encode(CborValue.FromIntMap(map)));
    }

    public static byte[] EncodeProcessUnsubscribe() =>
        EncodeFrame(WireMessageType.ProcessUnsubscribe, CborCodec.Encode(CborValue.FromIntMap(new Dictionary<ulong, CborValue>())));

    public static byte[] EncodeProcessListTick(ProcessListTickMessage msg) =>
        EncodeFrame(WireMessageType.ProcessListTick, CborCodec.Encode(CborValue.FromIntMap(new Dictionary<ulong, CborValue>
        {
            [0] = CborValue.FromInt(msg.TimestampUnixMs),
            [1] = CborValue.FromArray(msg.Processes.Select(EncodeProcess).ToArray())
        })));

    public static byte[] EncodeSingleProcessTick(SingleProcessTickMessage msg) =>
        EncodeFrame(WireMessageType.SingleProcessTick, CborCodec.Encode(CborValue.FromIntMap(new Dictionary<ulong, CborValue>
        {
            [0] = CborValue.FromInt(msg.TimestampUnixMs),
            [1] = msg.Process is not null ? EncodeProcess(msg.Process) : CborValue.NullValue
        })));

    public static byte[] EncodePing(PingMessage msg) =>
        EncodeFrame(WireMessageType.Ping, CborCodec.Encode(CborValue.FromIntMap(new Dictionary<ulong, CborValue>
        {
            [0] = CborValue.FromUInt(msg.Seq),
            [1] = CborValue.FromInt(msg.SentUnixMs)
        })));

    public static byte[] EncodePong(PongMessage msg) =>
        EncodeFrame(WireMessageType.Pong, CborCodec.Encode(CborValue.FromIntMap(new Dictionary<ulong, CborValue>
        {
            [0] = CborValue.FromUInt(msg.Seq),
            [1] = CborValue.FromInt(msg.SentUnixMs)
        })));

    public static byte[] EncodeError(WireErrorMessage msg) =>
        EncodeFrame(WireMessageType.Error, CborCodec.Encode(CborValue.FromIntMap(new Dictionary<ulong, CborValue>
        {
            [0] = CborValue.FromUInt((ulong)msg.Code),
            [1] = CborValue.FromText(msg.Message)
        })));

    // ---- Message Decoders (payload bytes without 5-byte frame header) ----

    public static ClientHelloMessage DecodeClientHello(ReadOnlySpan<byte> payload)
    {
        var map = CborCodec.Decode(payload).AsIntMap();
        return new ClientHelloMessage(
            ProtocolVersion: RequireKey(map, 0).AsInt32(),
            Token: RequireKey(map, 1).AsText(),
            ClientName: RequireKey(map, 2).AsText(),
            IntervalMs: AppSettings.NormalizeSamplingIntervalMs(RequireKey(map, 3).AsInt32()));
    }

    public static ServerManifestMessage DecodeServerManifest(ReadOnlySpan<byte> payload)
    {
        var map = CborCodec.Decode(payload).AsIntMap();
        return new ServerManifestMessage(
            ProtocolVersion: RequireKey(map, 0).AsInt32(),
            AgentId: RequireKey(map, 1).AsText(),
            Hostname: RequireKey(map, 2).AsText(),
            OsKind: RequireKey(map, 3).AsText(),
            OsVersion: RequireKey(map, 4).AsText(),
            Arch: RequireKey(map, 5).AsText(),
            AgentVersion: RequireKey(map, 6).AsText(),
            CpuName: RequireKey(map, 7).AsText(),
            PhysicalCoreCount: RequireKey(map, 8).AsInt32(),
            LogicalThreadCount: RequireKey(map, 9).AsInt32(),
            PhysicalCoreLabels: RequireKey(map, 10).AsArray().Select(v => v.AsText()).ToArray(),
            LogicalThreadLabels: RequireKey(map, 11).AsArray().Select(v => v.AsText()).ToArray(),
            GpuName: RequireKey(map, 12).AsText(),
            GpuVramTotalMB: OptionalKey(map, 13)?.AsNullableDouble(),
            MemoryTotalGB: RequireKey(map, 14).AsDouble(),
            DriveNames: RequireKey(map, 15).AsArray().Select(v => v.AsText()).ToArray(),
            FanNames: RequireKey(map, 16).AsArray().Select(v => v.AsText()).ToArray(),
            NpuName: OptionalKey(map, 17)?.AsNullableText(),
            HasBattery: RequireKey(map, 18).AsBool(),
            IsElevated: RequireKey(map, 19).AsBool(),
            HasHardwareSensors: RequireKey(map, 20).AsBool());
    }

    public static SetCadenceMessage DecodeSetCadence(ReadOnlySpan<byte> payload)
    {
        var map = CborCodec.Decode(payload).AsIntMap();
        return new SetCadenceMessage(AppSettings.NormalizeSamplingIntervalMs(RequireKey(map, 0).AsInt32()));
    }

    public static TelemetryTickMessage DecodeTelemetryTick(ReadOnlySpan<byte> payload)
    {
        var map = CborCodec.Decode(payload).AsIntMap();

        var gpuArr = RequireArrayLen(RequireKey(map, 10), 8);
        var gpu = new WireGpuMetrics(
            gpuArr[0].AsNullableDouble(),
            gpuArr[1].AsNullableDouble(),
            gpuArr[2].AsNullableDouble(),
            gpuArr[3].AsNullableDouble(),
            gpuArr[4].AsNullableDouble(),
            gpuArr[5].AsNullableDouble(),
            gpuArr[6].AsNullableDouble(),
            gpuArr[7].AsBool());

        var memArr = RequireArrayLen(RequireKey(map, 11), 6);
        var mem = new WireMemoryMetrics(
            memArr[0].AsDouble(),
            memArr[1].AsDouble(),
            memArr[2].AsNullableDouble(),
            memArr[3].AsNullableDouble(),
            memArr[4].AsNullableDouble(),
            memArr[5].AsDouble());

        var temps = RequireKey(map, 12).AsArray().Select(item =>
        {
            var a = RequireArrayLen(item, 3);
            return new TemperatureReading(a[0].AsText(), a[1].AsText(), a[2].AsDouble());
        }).ToArray();

        var pwrArr = RequireArrayLen(RequireKey(map, 13), 5);
        var batArr = RequireArrayLen(pwrArr[4], 5);
        var power = new WirePowerMetrics(
            pwrArr[0].AsNullableDouble(),
            pwrArr[1].AsNullableDouble(),
            pwrArr[2].AsNullableDouble(),
            pwrArr[3].AsArray().Select(v => v.AsDouble()).ToArray(),
            new BatteryTelemetry(
                batArr[0].AsBool(),
                batArr[1].AsNullableDouble(),
                batArr[2].AsNullableDouble(),
                batArr[3].AsNullableBool(),
                batArr[4].AsNullableText()));

        var stoArr = RequireArrayLen(RequireKey(map, 14), 4);
        var drives = stoArr[3].AsArray().Select(item =>
        {
            var a = RequireArrayLen(item, 4);
            return new WireDriveMetrics(
                a[0].AsNullableDouble(),
                a[1].AsNullableDouble(),
                a[2].AsNullableDouble(),
                a[3].AsNullableDouble());
        }).ToArray();
        var storage = new WireStorageMetrics(
            stoArr[0].AsDouble(),
            stoArr[1].AsDouble(),
            stoArr[2].AsNullableDouble(),
            drives);

        var netArr = RequireArrayLen(RequireKey(map, 15), 5);
        var network = new NetworkTelemetry(
            netArr[0].AsText(),
            netArr[1].AsDouble(),
            netArr[2].AsDouble(),
            netArr[3].AsNullableText(),
            netArr[4].AsBool());

        var npuArr = RequireArrayLen(RequireKey(map, 16), 2);
        var npu = new WireNpuMetrics(npuArr[0].AsBool(), npuArr[1].AsNullableDouble());

        return new TelemetryTickMessage(
            TimestampUnixMs: RequireKey(map, 0).AsInt64(),
            UptimeSeconds: RequireKey(map, 1).AsDouble(),
            ProcessCount: RequireKey(map, 2).AsInt32(),
            ThreadCount: RequireKey(map, 3).AsInt32(),
            CpuTotalLoadPercent: RequireKey(map, 4).AsDouble(),
            CpuClockMHz: OptionalKey(map, 5)?.AsNullableDouble(),
            CpuPackageTempC: OptionalKey(map, 6)?.AsNullableDouble(),
            CpuPowerWatts: OptionalKey(map, 7)?.AsNullableDouble(),
            PhysicalCoreMetrics: RequireKey(map, 8).AsArray().Select(DecodeCore).ToArray(),
            LogicalThreadMetrics: RequireKey(map, 9).AsArray().Select(DecodeCore).ToArray(),
            Gpu: gpu,
            Memory: mem,
            Temperatures: temps,
            Power: power,
            Storage: storage,
            Network: network,
            Npu: npu);
    }

    public static ProcessSubscribeMessage DecodeProcessSubscribe(ReadOnlySpan<byte> payload)
    {
        var map = CborCodec.Decode(payload).AsIntMap();
        ulong modeRaw = RequireKey(map, 0).AsUInt64();
        if (modeRaw != (ulong)ProcessSubscriptionMode.All && modeRaw != (ulong)ProcessSubscriptionMode.Single)
        {
            throw new CborFormatException($"Invalid ProcessSubscriptionMode {modeRaw}.");
        }

        int? pid = OptionalKey(map, 1)?.AsNullableInt32();
        return new ProcessSubscribeMessage((ProcessSubscriptionMode)modeRaw, pid);
    }

    public static ProcessUnsubscribeMessage DecodeProcessUnsubscribe(ReadOnlySpan<byte> payload)
    {
        _ = CborCodec.Decode(payload).AsIntMap();
        return new ProcessUnsubscribeMessage();
    }

    public static ProcessListTickMessage DecodeProcessListTick(ReadOnlySpan<byte> payload)
    {
        var map = CborCodec.Decode(payload).AsIntMap();
        return new ProcessListTickMessage(
            TimestampUnixMs: RequireKey(map, 0).AsInt64(),
            Processes: RequireKey(map, 1).AsArray().Select(DecodeProcess).ToArray());
    }

    public static SingleProcessTickMessage DecodeSingleProcessTick(ReadOnlySpan<byte> payload)
    {
        var map = CborCodec.Decode(payload).AsIntMap();
        CborValue procVal = RequireKey(map, 1);
        return new SingleProcessTickMessage(
            TimestampUnixMs: RequireKey(map, 0).AsInt64(),
            Process: procVal.Kind == CborValueKind.Null ? null : DecodeProcess(procVal));
    }

    public static PingMessage DecodePing(ReadOnlySpan<byte> payload)
    {
        var map = CborCodec.Decode(payload).AsIntMap();
        return new PingMessage(RequireKey(map, 0).AsUInt64(), RequireKey(map, 1).AsInt64());
    }

    public static PongMessage DecodePong(ReadOnlySpan<byte> payload)
    {
        var map = CborCodec.Decode(payload).AsIntMap();
        return new PongMessage(RequireKey(map, 0).AsUInt64(), RequireKey(map, 1).AsInt64());
    }

    public static WireErrorMessage DecodeError(ReadOnlySpan<byte> payload)
    {
        var map = CborCodec.Decode(payload).AsIntMap();
        ulong code = RequireKey(map, 0).AsUInt64();
        return new WireErrorMessage((WireErrorCode)code, RequireKey(map, 1).AsText());
    }

    // ---- Internal Helpers ----

    private static CborValue SafeFloat(double value) =>
        CborValue.FromFloat64(double.IsFinite(value) ? value : 0.0);

    private static CborValue EncodeCore(WireCoreMetrics c) => CborValue.FromArray([
        SafeFloat(c.LoadPercent),
        CborValue.FromNullableDouble(c.ClockMHz),
        CborValue.FromNullableDouble(c.TemperatureC),
        CborValue.FromNullableDouble(c.PowerWatts)
    ]);

    private static WireCoreMetrics DecodeCore(CborValue v)
    {
        var a = RequireArrayLen(v, 4);
        return new WireCoreMetrics(
            a[0].AsDouble(),
            a[1].AsNullableDouble(),
            a[2].AsNullableDouble(),
            a[3].AsNullableDouble());
    }

    private static CborValue EncodeProcess(ProcessMetricsSnapshot p) => CborValue.FromArray([
        CborValue.FromInt(p.Pid),
        CborValue.FromNullableInt(p.ParentPid),
        CborValue.FromText(p.Name),
        SafeFloat(p.CpuPercent),
        CborValue.FromInt(p.WorkingSetBytes),
        CborValue.FromInt(p.PrivateBytes),
        SafeFloat(p.DiskBytesPerSec),
        CborValue.FromNullableDouble(p.GpuPercent),
        CborValue.FromInt(p.ThreadCount),
        CborValue.FromInt(p.HandleCount),
        CborValue.FromNullableDouble(p.Uptime?.TotalSeconds),
        CborValue.FromBool(p.IsExited),
        CborValue.FromNullableInt(p.CreateTimeUtc?.ToUnixTimeMilliseconds())
    ]);

    private static ProcessMetricsSnapshot DecodeProcess(CborValue v)
    {
        var a = RequireArrayLen(v, 13);
        double? uptimeSec = a[10].AsNullableDouble();
        long? createMs = a[12].AsNullableInt64();
        return new ProcessMetricsSnapshot(
            Pid: a[0].AsInt32(),
            ParentPid: a[1].AsNullableInt32(),
            Name: a[2].AsText(),
            CpuPercent: a[3].AsDouble(),
            WorkingSetBytes: a[4].AsInt64(),
            PrivateBytes: a[5].AsInt64(),
            DiskBytesPerSec: a[6].AsDouble(),
            GpuPercent: a[7].AsNullableDouble(),
            ThreadCount: a[8].AsInt32(),
            HandleCount: a[9].AsInt32(),
            Uptime: uptimeSec is double u && double.IsFinite(u) && u >= 0 ? TimeSpan.FromSeconds(u) : null,
            IsExited: a[11].AsBool(),
            CreateTimeUtc: createMs is long ms ? DateTimeOffset.FromUnixTimeMilliseconds(ms) : null);
    }

    private static CborValue RequireKey(IReadOnlyDictionary<ulong, CborValue> map, ulong key)
    {
        if (!map.TryGetValue(key, out CborValue? value))
        {
            throw new CborFormatException($"Missing required CBOR key {key}.");
        }
        return value;
    }

    private static CborValue? OptionalKey(IReadOnlyDictionary<ulong, CborValue> map, ulong key) =>
        map.TryGetValue(key, out CborValue? value) ? value : null;

    private static IReadOnlyList<CborValue> RequireArrayLen(CborValue val, int minLength)
    {
        var arr = val.AsArray();
        if (arr.Count < minLength)
        {
            throw new CborFormatException($"Expected CBOR array of length >= {minLength}, got {arr.Count}.");
        }
        return arr;
    }
}

/// <summary>
/// Reassembles a static <see cref="ServerManifestMessage"/> and a dynamic <see cref="TelemetryTickMessage"/>
/// into a full <see cref="SystemTelemetrySnapshot"/> compatible with all Tessel dashboard views.
/// </summary>
public static class RemoteSnapshotReassembler
{
    public static SystemTelemetrySnapshot Reassemble(ServerManifestMessage manifest, TelemetryTickMessage tick)
    {
        ArgumentNullException.ThrowIfNull(manifest);
        ArgumentNullException.ThrowIfNull(tick);

        // Rebuild physical core samples with defensive fallback labels on count mismatch
        var physicalCores = new CoreSample[tick.PhysicalCoreMetrics.Count];
        for (int i = 0; i < tick.PhysicalCoreMetrics.Count; i++)
        {
            string label = i < manifest.PhysicalCoreLabels.Count
                ? manifest.PhysicalCoreLabels[i]
                : $"C{i}";
            WireCoreMetrics c = tick.PhysicalCoreMetrics[i];
            physicalCores[i] = new CoreSample(i, label, c.LoadPercent, c.ClockMHz, c.TemperatureC, c.PowerWatts);
        }

        var logicalThreads = new CoreSample[tick.LogicalThreadMetrics.Count];
        for (int i = 0; i < tick.LogicalThreadMetrics.Count; i++)
        {
            string label = i < manifest.LogicalThreadLabels.Count
                ? manifest.LogicalThreadLabels[i]
                : $"T{i}";
            WireCoreMetrics c = tick.LogicalThreadMetrics[i];
            logicalThreads[i] = new CoreSample(i, label, c.LoadPercent, c.ClockMHz, c.TemperatureC, c.PowerWatts);
        }

        var drives = new StorageDriveTelemetry[tick.Storage.Drives.Count];
        for (int i = 0; i < tick.Storage.Drives.Count; i++)
        {
            string name = i < manifest.DriveNames.Count
                ? manifest.DriveNames[i]
                : $"Drive #{i + 1}";
            WireDriveMetrics d = tick.Storage.Drives[i];
            drives[i] = new StorageDriveTelemetry(name, d.TemperatureC, d.ReadBytesPerSec, d.WriteBytesPerSec, d.ActivePercent);
        }

        var fans = new FanReading[tick.Power.FanRpms.Count];
        for (int i = 0; i < tick.Power.FanRpms.Count; i++)
        {
            string name = i < manifest.FanNames.Count
                ? manifest.FanNames[i]
                : $"Fan #{i + 1}";
            fans[i] = new FanReading(name, tick.Power.FanRpms[i]);
        }

        return new SystemTelemetrySnapshot(
            TimestampUtc: DateTimeOffset.FromUnixTimeMilliseconds(tick.TimestampUnixMs),
            Uptime: TimeSpan.FromSeconds(Math.Max(0.0, tick.UptimeSeconds)),
            ProcessCount: tick.ProcessCount,
            ThreadCount: tick.ThreadCount,
            IsElevated: manifest.IsElevated,
            HasHardwareSensors: manifest.HasHardwareSensors,
            Cpu: new CpuTelemetry(
                Name: manifest.CpuName,
                TotalLoadPercent: tick.CpuTotalLoadPercent,
                ClockMHz: tick.CpuClockMHz,
                PackageTempC: tick.CpuPackageTempC,
                PowerWatts: tick.CpuPowerWatts,
                PhysicalCoreCount: Math.Max(manifest.PhysicalCoreCount, physicalCores.Length),
                LogicalThreadCount: Math.Max(manifest.LogicalThreadCount, logicalThreads.Length),
                LogicalThreads: logicalThreads,
                PhysicalCores: physicalCores),
            Gpu: new GpuTelemetry(
                Name: manifest.GpuName,
                UtilizationPercent: tick.Gpu.UtilizationPercent,
                CoreClockMHz: tick.Gpu.CoreClockMHz,
                TemperatureC: tick.Gpu.TemperatureC,
                HotspotTempC: tick.Gpu.HotspotTempC,
                PowerWatts: tick.Gpu.PowerWatts,
                VramUsedMB: tick.Gpu.VramUsedMB,
                VramTotalMB: manifest.GpuVramTotalMB,
                SharedMemoryUsedMB: tick.Gpu.SharedMemoryUsedMB,
                IsSharedPackagePower: tick.Gpu.IsSharedPackagePower),
            Memory: new MemoryTelemetry(
                UsedGB: tick.Memory.UsedGB,
                TotalGB: manifest.MemoryTotalGB,
                AvailableGB: tick.Memory.AvailableGB,
                CommittedGB: tick.Memory.CommittedGB,
                CommitLimitGB: tick.Memory.CommitLimitGB,
                CachedGB: tick.Memory.CachedGB,
                UsedPercent: tick.Memory.UsedPercent),
            Temperatures: tick.Temperatures,
            PowerCooling: new PowerCoolingTelemetry(
                CpuPowerWatts: tick.Power.CpuPowerWatts,
                GpuPowerWatts: tick.Power.GpuPowerWatts,
                TotalSystemWatts: tick.Power.TotalSystemWatts,
                Fans: fans,
                Battery: tick.Power.Battery),
            Storage: new StorageTelemetry(
                TotalReadBytesPerSec: tick.Storage.TotalReadBytesPerSec,
                TotalWriteBytesPerSec: tick.Storage.TotalWriteBytesPerSec,
                MaxActivePercent: tick.Storage.MaxActivePercent,
                Drives: drives),
            Network: tick.Network,
            Npu: new NpuTelemetry(
                IsAvailable: tick.Npu.IsAvailable,
                Name: manifest.NpuName,
                UtilizationPercent: tick.Npu.UtilizationPercent));
    }
}

/// <summary>
/// Helpers for endpoint parsing, SHA-256 certificate fingerprint formatting, constant-time token checks,
/// and exponential reconnect backoff.
/// </summary>
public static class RemoteEndpointHelpers
{
    private static readonly int[] ReconnectBackoffScheduleMs = [1000, 2000, 4000, 8000, 15000, 30000];

    /// <summary>
    /// Formats a 32-byte SHA-256 digest as uppercase colon-separated hex pairs (AA:BB:...).
    /// </summary>
    public static string FormatFingerprintSha256(ReadOnlySpan<byte> sha256)
    {
        if (sha256.Length != 32)
        {
            throw new ArgumentException("SHA-256 digest must be exactly 32 bytes.", nameof(sha256));
        }

        return string.Join(':', sha256.ToArray().Select(b => b.ToString("X2", CultureInfo.InvariantCulture)));
    }

    /// <summary>
    /// Normalizes a SHA-256 fingerprint string (with or without colons/spaces) into canonical uppercase AA:BB:... form.
    /// </summary>
    public static string NormalizeFingerprint(string? fingerprint)
    {
        if (string.IsNullOrWhiteSpace(fingerprint))
        {
            return string.Empty;
        }

        string hex = new string(fingerprint.Where(Uri.IsHexDigit).ToArray()).ToUpperInvariant();
        if (hex.Length != 64)
        {
            return string.Empty;
        }

        var parts = new string[32];
        for (int i = 0; i < 32; i++)
        {
            parts[i] = hex.Substring(i * 2, 2);
        }
        return string.Join(':', parts);
    }

    /// <summary>
    /// Compares two strings in fixed time using UTF-8 byte equality to prevent timing leaks on pairing tokens.
    /// </summary>
    public static bool FixedTimeTokenEquals(string? left, string? right)
    {
        if (string.IsNullOrEmpty(left) || string.IsNullOrEmpty(right))
        {
            return false;
        }

        byte[] a = System.Text.Encoding.UTF8.GetBytes(left);
        byte[] b = System.Text.Encoding.UTF8.GetBytes(right);
        return CryptographicOperations.FixedTimeEquals(a, b);
    }

    /// <summary>
    /// Parses a user-entered host or host:port string (including bracketed IPv6) for inline Ctrl+N pairing.
    /// </summary>
    public static bool TryParseEndpoint(string? input, out string host, out int port)
    {
        host = string.Empty;
        port = TesselWireConstants.DefaultPort;

        if (string.IsNullOrWhiteSpace(input))
        {
            return false;
        }

        string trimmed = input.Trim();
        if (trimmed.Contains(' ', StringComparison.Ordinal) || trimmed.Contains('\t', StringComparison.Ordinal))
        {
            return false;
        }

        // Bracketed IPv6: [::1] or [::1]:7483
        if (trimmed.StartsWith('['))
        {
            int close = trimmed.IndexOf(']');
            if (close <= 1)
            {
                return false;
            }

            string ipv6Host = trimmed.Substring(1, close - 1);
            if (close == trimmed.Length - 1)
            {
                host = ipv6Host;
                return true;
            }

            if (trimmed[close + 1] != ':')
            {
                return false;
            }

            if (!int.TryParse(trimmed[(close + 2)..], NumberStyles.None, CultureInfo.InvariantCulture, out int parsedPort) ||
                parsedPort < 1 || parsedPort > 65535)
            {
                return false;
            }

            host = ipv6Host;
            port = parsedPort;
            return true;
        }

        int colonIdx = trimmed.LastIndexOf(':');
        if (colonIdx > 0 && trimmed.IndexOf(':') == colonIdx)
        {
            string h = trimmed[..colonIdx];
            string p = trimmed[(colonIdx + 1)..];
            if (string.IsNullOrWhiteSpace(h) ||
                !int.TryParse(p, NumberStyles.None, CultureInfo.InvariantCulture, out int parsedPort) ||
                parsedPort < 1 || parsedPort > 65535)
            {
                return false;
            }

            if (!IsValidHostToken(h))
            {
                return false;
            }

            host = h;
            port = parsedPort;
            return true;
        }

        if (!IsValidHostToken(trimmed))
        {
            return false;
        }

        // Require at least a dot (IP/FQDN), localhost, or explicit port to distinguish endpoints from casual text queries
        if (!trimmed.Contains('.', StringComparison.Ordinal) &&
            !string.Equals(trimmed, "localhost", StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        host = trimmed;
        port = TesselWireConstants.DefaultPort;
        return true;
    }

    /// <summary>
    /// Computes deterministic exponential reconnect backoff in milliseconds (1s → 2s → 4s → 8s → 15s → 30s cap).
    /// </summary>
    public static int ComputeReconnectBackoffMs(int attempt)
    {
        int clamped = Math.Clamp(attempt, 0, ReconnectBackoffScheduleMs.Length - 1);
        return ReconnectBackoffScheduleMs[clamped];
    }

    private static bool IsValidHostToken(string h)
    {
        if (h.Length == 0 || h.Length > 253)
        {
            return false;
        }

        foreach (char c in h)
        {
            if (!(char.IsLetterOrDigit(c) || c is '.' or '-' or '_'))
            {
                return false;
            }
        }
        return true;
    }
}
