using System.Text.Json;
using System.Text.Json.Serialization;
using Tessel.Core;
using Xunit;

namespace Tessel.Core.Tests;

/// <summary>
/// Validates <see cref="Tessel.Core"/> against the shared cross-platform JSON truth pack
/// under <c>shared/</c> so C# (Windows) and Swift (macOS) stay mathematically identical.
/// </summary>
public sealed class SharedConformanceTests
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true,
        Converters = { new JsonStringEnumConverter() }
    };

    private static string ResolveSharedPath(params string[] relativeParts)
    {
        string? dir = AppContext.BaseDirectory;
        while (!string.IsNullOrEmpty(dir))
        {
            string candidate = Path.Combine(dir, "shared", "design-tokens.json");
            if (File.Exists(candidate))
            {
                return Path.Combine([dir, "shared", .. relativeParts]);
            }

            dir = Directory.GetParent(dir)?.FullName;
        }

        throw new DirectoryNotFoundException("Could not locate repository shared/ directory.");
    }

    private static JsonDocument LoadJson(params string[] relativeParts)
    {
        string path = ResolveSharedPath(relativeParts);
        Assert.True(File.Exists(path), $"Missing shared fixture: {path}");
        return JsonDocument.Parse(File.ReadAllText(path));
    }

    [Fact]
    public void DesignTokens_ThresholdsAndLayoutConstantsMatchCore()
    {
        using JsonDocument doc = LoadJson("design-tokens.json");
        JsonElement root = doc.RootElement;

        JsonElement thresholds = root.GetProperty("thresholds");
        Assert.Equal(ThermalThresholdClassifier.WarmTempC, thresholds.GetProperty("warmTempC").GetDouble());
        Assert.Equal(ThermalThresholdClassifier.HotTempC, thresholds.GetProperty("hotTempC").GetDouble());
        Assert.Equal(ThermalThresholdClassifier.WarmLoadPercent, thresholds.GetProperty("warmLoadPercent").GetDouble());
        Assert.Equal(ThermalThresholdClassifier.HotLoadPercent, thresholds.GetProperty("hotLoadPercent").GetDouble());

        JsonElement layout = root.GetProperty("layout");
        Assert.Equal(WindowBoundsClamper.MinWidth, layout.GetProperty("minWindowWidth").GetDouble());
        Assert.Equal(WindowBoundsClamper.MinHeight, layout.GetProperty("minWindowHeight").GetDouble());
        Assert.Equal(LayoutModeResolver.MiniStripMaxWidth, layout.GetProperty("miniStripMaxWidth").GetDouble());
        Assert.Equal(LayoutModeResolver.CompactMaxWidth, layout.GetProperty("compactMaxWidth").GetDouble());
        Assert.Equal(LayoutModeResolver.MediumMaxWidth, layout.GetProperty("mediumMaxWidth").GetDouble());

        JsonElement density = layout.GetProperty("tileDensity");
        Assert.Equal(TileDensityResolver.MicroMaxWidth, density.GetProperty("microMaxWidth").GetDouble());
        Assert.Equal(TileDensityResolver.MicroMaxHeight, density.GetProperty("microMaxHeight").GetDouble());
        Assert.Equal(TileDensityResolver.ThermalsPowerMicroMaxHeight, density.GetProperty("thermalsPowerMicroMaxHeight").GetDouble());
        Assert.Equal(TileDensityResolver.CompactMaxWidth, density.GetProperty("compactMaxWidth").GetDouble());
        Assert.Equal(TileDensityResolver.CompactMaxHeight, density.GetProperty("compactMaxHeight").GetDouble());

        JsonElement sampling = root.GetProperty("sampling");
        Assert.Equal(AppSettings.FastIntervalMs, sampling.GetProperty("fastIntervalMs").GetInt32());
        Assert.Equal(AppSettings.DefaultIntervalMs, sampling.GetProperty("defaultIntervalMs").GetInt32());
        Assert.Equal(AppSettings.SlowIntervalMs, sampling.GetProperty("slowIntervalMs").GetInt32());
        Assert.Equal(HistoryWindowCalculator.DefaultHistoryWindow.TotalSeconds, sampling.GetProperty("historyWindowSeconds").GetDouble());

        // Validate heatmap idle and endpoint stops directly against SiliconDieHeatmapMapper
        JsonElement heatmap = root.GetProperty("siliconDieHeatmap");
        HeatmapCellVisual idle = SiliconDieHeatmapMapper.Map(null);
        AssertRgb(heatmap.GetProperty("idleFill"), idle.FillColor);
        AssertRgb(heatmap.GetProperty("idleBorder"), idle.BorderColor);
        AssertRgb(heatmap.GetProperty("mutedText"), idle.TextColor);

        foreach (JsonElement stop in heatmap.GetProperty("stops").EnumerateArray())
        {
            double pct = stop.GetProperty("stop").GetDouble() * 100.0;
            HeatmapCellVisual mapped = SiliconDieHeatmapMapper.Map(pct);
            AssertRgb(stop.GetProperty("fill"), mapped.FillColor);
            AssertRgb(stop.GetProperty("border"), mapped.BorderColor);
        }
    }

    [Fact]
    public void Conformance_BentoPacking_MatchesAllGoldenVectors()
    {
        using JsonDocument doc = LoadJson("conformance-tests", "bento-packing.json");
        int count = 0;

        foreach (JsonElement tc in doc.RootElement.GetProperty("cases").EnumerateArray())
        {
            count++;
            JsonElement input = tc.GetProperty("input");
            JsonElement expected = tc.GetProperty("expected");

            BentoPackingPlan actual = BentoGridPackingSolver.Solve(
                input.GetProperty("viewportWidth").GetDouble(),
                input.GetProperty("viewportHeight").GetDouble(),
                input.GetProperty("includeNpu").GetBoolean(),
                input.GetProperty("allowMiniStrip").GetBoolean());

            Assert.Equal(expected.GetProperty("disposition").GetString(), actual.Disposition.ToString());
            Assert.Equal(expected.GetProperty("viewportWidth").GetDouble(), actual.ViewportWidth, 6);
            Assert.Equal(expected.GetProperty("viewportHeight").GetDouble(), actual.ViewportHeight, 6);

            JsonElement[] expectedPlacements = expected.GetProperty("placements").EnumerateArray().ToArray();
            Assert.Equal(expectedPlacements.Length, actual.Placements.Count);

            for (int i = 0; i < expectedPlacements.Length; i++)
            {
                JsonElement ep = expectedPlacements[i];
                TilePlacement ap = actual.Placements[i];
                Assert.Equal(ep.GetProperty("tileId").GetString(), ap.TileId.ToString());
                Assert.Equal(ep.GetProperty("x").GetDouble(), ap.X, 6);
                Assert.Equal(ep.GetProperty("y").GetDouble(), ap.Y, 6);
                Assert.Equal(ep.GetProperty("width").GetDouble(), ap.Width, 6);
                Assert.Equal(ep.GetProperty("height").GetDouble(), ap.Height, 6);
                Assert.Equal(ep.GetProperty("densityTier").GetString(), ap.DensityTier.ToString());
            }
        }

        Assert.True(count >= 25);
    }

    [Fact]
    public void Conformance_SiliconDieHeatmap_MatchesAllGoldenVectors()
    {
        using JsonDocument doc = LoadJson("conformance-tests", "silicon-die-heatmap.json");

        foreach (JsonElement tc in doc.RootElement.GetProperty("mapCases").EnumerateArray())
        {
            double? load = GetNullableDouble(tc, "loadPercent");
            JsonElement expected = tc.GetProperty("expected");
            HeatmapCellVisual actual = SiliconDieHeatmapMapper.Map(load);

            Assert.Equal(expected.GetProperty("normalizedLoad").GetDouble(), actual.NormalizedLoad, 6);
            Assert.Equal(expected.GetProperty("relativeLuminance").GetDouble(), actual.RelativeLuminance, 6);
            AssertRgb(expected.GetProperty("fillColor"), actual.FillColor);
            AssertRgb(expected.GetProperty("borderColor"), actual.BorderColor);
            AssertRgb(expected.GetProperty("textColor"), actual.TextColor);
            Assert.Equal(expected.GetProperty("glowOpacity").GetDouble(), actual.GlowOpacity, 6);
        }

        foreach (JsonElement gc in doc.RootElement.GetProperty("gridCases").EnumerateArray())
        {
            JsonElement input = gc.GetProperty("input");
            JsonElement expected = gc.GetProperty("expected");
            SiliconDieGridDimensions actual = SiliconDieHeatmapMapper.ComputeGrid(
                input.GetProperty("tileCount").GetInt32(),
                input.GetProperty("availableWidth").GetDouble(),
                input.GetProperty("availableHeight").GetDouble());

            Assert.Equal(expected.GetProperty("columns").GetInt32(), actual.Columns);
            Assert.Equal(expected.GetProperty("rows").GetInt32(), actual.Rows);
        }
    }

    [Fact]
    public void Conformance_TelemetryFormatterAndTooltips_MatchAllGoldenVectors()
    {
        using JsonDocument doc = LoadJson("conformance-tests", "telemetry-formatter.json");
        JsonElement root = doc.RootElement;

        foreach (JsonElement c in root.GetProperty("percentCases").EnumerateArray())
        {
            Assert.Equal(c.GetProperty("expected").GetString(), TelemetryFormatter.Percent(GetNullableDouble(c, "value"), c.GetProperty("decimals").GetInt32()));
        }

        foreach (JsonElement c in root.GetProperty("temperatureCases").EnumerateArray())
        {
            Assert.Equal(c.GetProperty("expected").GetString(), TelemetryFormatter.Temperature(GetNullableDouble(c, "value")));
        }

        foreach (JsonElement c in root.GetProperty("wattsCases").EnumerateArray())
        {
            Assert.Equal(c.GetProperty("expected").GetString(), TelemetryFormatter.Watts(GetNullableDouble(c, "value")));
        }

        foreach (JsonElement c in root.GetProperty("gpuPowerCases").EnumerateArray())
        {
            Assert.Equal(
                c.GetProperty("expected").GetString(),
                TelemetryFormatter.GpuPower(GetNullableDouble(c, "watts"), c.GetProperty("isSharedPackagePower").GetBoolean(), c.GetProperty("compact").GetBoolean()));
        }

        foreach (JsonElement c in root.GetProperty("frequencyCases").EnumerateArray())
        {
            Assert.Equal(c.GetProperty("expected").GetString(), TelemetryFormatter.FrequencyMHz(GetNullableDouble(c, "value")));
        }

        foreach (JsonElement c in root.GetProperty("bytesCases").EnumerateArray())
        {
            long? val = c.GetProperty("value").ValueKind == JsonValueKind.Null ? null : c.GetProperty("value").GetInt64();
            Assert.Equal(c.GetProperty("expected").GetString(), TelemetryFormatter.Bytes(val));
        }

        foreach (JsonElement c in root.GetProperty("megabytesCases").EnumerateArray())
        {
            Assert.Equal(c.GetProperty("expected").GetString(), TelemetryFormatter.Megabytes(GetNullableDouble(c, "value")));
        }

        foreach (JsonElement c in root.GetProperty("bytesPerSecCases").EnumerateArray())
        {
            Assert.Equal(c.GetProperty("expected").GetString(), TelemetryFormatter.BytesPerSec(GetNullableDouble(c, "value")));
        }

        foreach (JsonElement c in root.GetProperty("networkRateCases").EnumerateArray())
        {
            Assert.Equal(c.GetProperty("expected").GetString(), TelemetryFormatter.NetworkRate(GetNullableDouble(c, "value")));
        }

        foreach (JsonElement c in root.GetProperty("rpmCases").EnumerateArray())
        {
            Assert.Equal(c.GetProperty("expected").GetString(), TelemetryFormatter.Rpm(GetNullableDouble(c, "value")));
        }

        foreach (JsonElement c in root.GetProperty("uptimeCases").EnumerateArray())
        {
            double? secs = GetNullableDouble(c, "seconds");
            Assert.Equal(c.GetProperty("expected").GetString(), TelemetryFormatter.Uptime(secs is double s ? TimeSpan.FromSeconds(s) : null));
        }

        foreach (JsonElement c in root.GetProperty("coreTooltipCases").EnumerateArray())
        {
            CoreSample sample = ParseCoreSample(c.GetProperty("sample"));
            Assert.Equal(c.GetProperty("expected").GetString(), CoreTooltipFormatter.Format(sample));
        }
    }

    [Fact]
    public void Conformance_ClassifiersAndLayout_MatchAllGoldenVectors()
    {
        using JsonDocument doc = LoadJson("conformance-tests", "classifiers-and-layout.json");
        JsonElement root = doc.RootElement;

        foreach (JsonElement c in root.GetProperty("layoutModeCases").EnumerateArray())
        {
            Assert.Equal(c.GetProperty("expected").GetString(), LayoutModeResolver.Resolve(c.GetProperty("width").GetDouble()).ToString());
        }

        foreach (JsonElement c in root.GetProperty("coreMatrixColumnCases").EnumerateArray())
        {
            Assert.Equal(c.GetProperty("expected").GetInt32(), LayoutModeResolver.ResolveCoreMatrixColumns(c.GetProperty("width").GetDouble(), c.GetProperty("tileCount").GetInt32()));
        }

        foreach (JsonElement c in root.GetProperty("tempSeverityCases").EnumerateArray())
        {
            Assert.Equal(c.GetProperty("expected").GetString(), ThermalThresholdClassifier.ClassifyTemperature(GetNullableDouble(c, "tempC")).ToString());
        }

        foreach (JsonElement c in root.GetProperty("loadSeverityCases").EnumerateArray())
        {
            Assert.Equal(c.GetProperty("expected").GetString(), ThermalThresholdClassifier.ClassifyLoad(GetNullableDouble(c, "percent")).ToString());
        }

        foreach (JsonElement c in root.GetProperty("thermalBarRatioCases").EnumerateArray())
        {
            Assert.Equal(c.GetProperty("expected").GetDouble(), ThermalThresholdClassifier.ComputeThermalBarRatio(GetNullableDouble(c, "tempC")), 6);
        }

        foreach (JsonElement c in root.GetProperty("tileDensityCases").EnumerateArray())
        {
            DashboardTileId tileId = Enum.Parse<DashboardTileId>(c.GetProperty("tileId").GetString()!);
            Assert.Equal(c.GetProperty("expected").GetString(), TileDensityResolver.Resolve(tileId, c.GetProperty("width").GetDouble(), c.GetProperty("height").GetDouble()).ToString());
        }

        foreach (JsonElement c in root.GetProperty("integratedGpuCases").EnumerateArray())
        {
            string? name = c.GetProperty("gpuName").ValueKind == JsonValueKind.Null ? null : c.GetProperty("gpuName").GetString();
            Assert.Equal(c.GetProperty("expected").GetBoolean(), IntegratedGpuClassifier.IsLikelyIntegratedGpu(name));
        }

        foreach (JsonElement c in root.GetProperty("samplingIntervalCases").EnumerateArray())
        {
            Assert.Equal(c.GetProperty("expectedMs").GetInt32(), AppSettings.NormalizeSamplingIntervalMs(c.GetProperty("inputMs").GetInt32()));
        }

        foreach (JsonElement c in root.GetProperty("titlebarActionsCases").EnumerateArray())
        {
            Assert.Equal(
                c.GetProperty("expected").GetBoolean(),
                LayoutModeResolver.ShouldShowTitlebarActions(
                    c.GetProperty("isWindowMiniStrip").GetBoolean(),
                    c.GetProperty("availableWidth").GetDouble(),
                    c.GetProperty("requiredWidth").GetDouble()));
        }
    }

    [Fact]
    public void Conformance_CoreAggregator_MatchesAllGoldenVectors()
    {
        using JsonDocument doc = LoadJson("conformance-tests", "core-aggregator.json");

        foreach (JsonElement tc in doc.RootElement.GetProperty("cases").EnumerateArray())
        {
            CoreSample[] threads = tc.GetProperty("logicalThreads").EnumerateArray().Select(ParseCoreSample).ToArray();
            double?[]? clocks = ParseNullableDoubleArray(tc, "physicalCoreClocksMHz");
            double?[]? temps = ParseNullableDoubleArray(tc, "physicalCoreTempsC");
            double?[]? powers = ParseNullableDoubleArray(tc, "physicalCorePowersWatts");

            IReadOnlyList<CoreSample> actual = CoreAggregator.AggregatePhysicalCores(
                threads,
                tc.GetProperty("physicalCoreCount").GetInt32(),
                clocks,
                temps,
                powers);

            CoreSample[] expected = tc.GetProperty("expected").EnumerateArray().Select(ParseCoreSample).ToArray();
            Assert.Equal(expected.Length, actual.Count);
            for (int i = 0; i < expected.Length; i++)
            {
                Assert.Equal(expected[i].Index, actual[i].Index);
                Assert.Equal(expected[i].Label, actual[i].Label);
                Assert.Equal(expected[i].LoadPercent, actual[i].LoadPercent, 6);
                AssertNullableEqual(expected[i].ClockMHz, actual[i].ClockMHz);
                AssertNullableEqual(expected[i].TemperatureC, actual[i].TemperatureC);
                AssertNullableEqual(expected[i].PowerWatts, actual[i].PowerWatts);
            }
        }
    }

    [Fact]
    public void Conformance_ProcessQuery_MatchesAllGoldenVectors()
    {
        using JsonDocument doc = LoadJson("conformance-tests", "process-query.json");
        JsonElement root = doc.RootElement;

        ProcessMetricsSnapshot[] processes = root.GetProperty("processes").EnumerateArray().Select(p => new ProcessMetricsSnapshot(
            Pid: p.GetProperty("pid").GetInt32(),
            ParentPid: p.GetProperty("parentPid").ValueKind == JsonValueKind.Null ? null : p.GetProperty("parentPid").GetInt32(),
            Name: p.GetProperty("name").GetString()!,
            CpuPercent: p.GetProperty("cpuPercent").GetDouble(),
            WorkingSetBytes: p.GetProperty("workingSetBytes").GetInt64(),
            PrivateBytes: p.GetProperty("privateBytes").GetInt64(),
            DiskBytesPerSec: p.GetProperty("diskBytesPerSec").GetDouble(),
            GpuPercent: GetNullableDouble(p, "gpuPercent"),
            ThreadCount: p.GetProperty("threadCount").GetInt32(),
            HandleCount: p.GetProperty("handleCount").GetInt32(),
            Uptime: GetNullableDouble(p, "uptimeSeconds") is double sec ? TimeSpan.FromSeconds(sec) : null,
            IsExited: p.GetProperty("isExited").GetBoolean())).ToArray();

        foreach (JsonElement c in root.GetProperty("cycleCases").EnumerateArray())
        {
            ProcessSortColumn current = Enum.Parse<ProcessSortColumn>(c.GetProperty("current").GetString()!);
            Assert.Equal(c.GetProperty("expected").GetString(), ProcessQueryEngine.CycleSort(current, c.GetProperty("delta").GetInt32()).ToString());
        }

        foreach (JsonElement c in root.GetProperty("columnMetaCases").EnumerateArray())
        {
            ProcessSortColumn col = Enum.Parse<ProcessSortColumn>(c.GetProperty("column").GetString()!);
            Assert.Equal(c.GetProperty("expectedDescending").GetBoolean(), ProcessQueryEngine.IsDescendingByDefault(col));
            Assert.Equal(c.GetProperty("expectedLabel").GetString(), ProcessQueryEngine.ColumnLabel(col));
        }

        foreach (JsonElement c in root.GetProperty("filterSortCases").EnumerateArray())
        {
            string? query = c.GetProperty("query").ValueKind == JsonValueKind.Null ? null : c.GetProperty("query").GetString();
            ProcessSortColumn sort = Enum.Parse<ProcessSortColumn>(c.GetProperty("sortColumn").GetString()!);
            int[] expectedPids = c.GetProperty("expectedPids").EnumerateArray().Select(x => x.GetInt32()).ToArray();
            int[] actualPids = ProcessQueryEngine.FilterAndSort(processes, query, sort).Select(p => p.Pid).ToArray();
            Assert.Equal(expectedPids, actualPids);
        }
    }

    [Fact]
    public void Conformance_HistoryStoreAndWindowBounds_MatchAllGoldenVectors()
    {
        using JsonDocument historyDoc = LoadJson("conformance-tests", "history-store.json");
        JsonElement hRoot = historyDoc.RootElement;

        var rb = new RingBuffer<double?>(4);
        rb.Add(10.0);
        rb.Add(20.0);
        rb.Add(null);
        rb.Add(40.0);
        rb.Add(50.0);
        Assert.Equal(ParseNullableDoubleArray(hRoot.GetProperty("ringBuffer"), "afterWrap"), rb.ToArray());

        rb.Resize(2);
        Assert.Equal(ParseNullableDoubleArray(hRoot.GetProperty("ringBuffer"), "afterShrinkTo2"), rb.ToArray());

        rb.Resize(5);
        rb.Add(60.0);
        Assert.Equal(ParseNullableDoubleArray(hRoot.GetProperty("ringBuffer"), "afterGrowTo5AndAdd60"), rb.ToArray());

        foreach (JsonElement wc in hRoot.GetProperty("windowCalculatorCases").EnumerateArray())
        {
            int actualCount = HistoryWindowCalculator.SampleCountForWindow(
                TimeSpan.FromSeconds(wc.GetProperty("windowSeconds").GetDouble()),
                TimeSpan.FromMilliseconds(wc.GetProperty("intervalMs").GetDouble()));
            Assert.Equal(wc.GetProperty("expectedCount").GetInt32(), actualCount);
        }

        using JsonDocument wbDoc = LoadJson("conformance-tests", "window-bounds.json");
        foreach (JsonElement c in wbDoc.RootElement.GetProperty("cases").EnumerateArray())
        {
            JsonElement input = c.GetProperty("input");
            JsonElement expected = c.GetProperty("expected");
            WindowBounds actual = WindowBoundsClamper.Clamp(
                GetNullableDouble(input, "savedLeft"),
                GetNullableDouble(input, "savedTop"),
                input.GetProperty("savedWidth").GetDouble(),
                input.GetProperty("savedHeight").GetDouble(),
                input.GetProperty("virtualLeft").GetDouble(),
                input.GetProperty("virtualTop").GetDouble(),
                input.GetProperty("virtualWidth").GetDouble(),
                input.GetProperty("virtualHeight").GetDouble());

            Assert.Equal(expected.GetProperty("left").GetDouble(), actual.Left, 6);
            Assert.Equal(expected.GetProperty("top").GetDouble(), actual.Top, 6);
            Assert.Equal(expected.GetProperty("width").GetDouble(), actual.Width, 6);
            Assert.Equal(expected.GetProperty("height").GetDouble(), actual.Height, 6);
        }
    }

    [Theory]
    [InlineData("nominal-desktop.json", false)]
    [InlineData("peak-npu-load.json", true)]
    [InlineData("missing-sensors.json", false)]
    [InlineData("apple-silicon-unified.json", true)]
    public void MockSnapshots_ParseAndProduceValidCoreSnapshots(string fileName, bool expectedNpuAvailable)
    {
        using JsonDocument doc = LoadJson("mock-snapshots", fileName);
        JsonElement root = doc.RootElement;
        JsonElement snap = root.GetProperty("snapshot");
        JsonElement npu = snap.GetProperty("npu");
        Assert.Equal(expectedNpuAvailable, npu.GetProperty("isAvailable").GetBoolean());
        Assert.True(root.GetProperty("processes").GetArrayLength() >= 1);

        // Verify mock snapshot can be fed into BentoGridPackingSolver without error
        BentoPackingPlan plan = BentoGridPackingSolver.Solve(1240, 746, npu.GetProperty("isAvailable").GetBoolean());
        Assert.Equal(expectedNpuAvailable ? 7 : 6, plan.Placements.Count);
    }

    [Fact]
    public void Conformance_RemoteProtocol_MatchesAllGoldenVectors()
    {
        using JsonDocument doc = LoadJson("conformance-tests", "remote-protocol.json");
        JsonElement root = doc.RootElement;

        Assert.Equal(TesselWireConstants.ProtocolVersion, root.GetProperty("protocolVersion").GetInt32());
        Assert.Equal(TesselWireConstants.DefaultPort, root.GetProperty("defaultPort").GetInt32());
        Assert.Equal(TesselWireConstants.MaxFramePayloadBytes, root.GetProperty("maxFramePayloadBytes").GetInt32());

        // CBOR primitive canonical encodings & round-trip decodings
        foreach (JsonElement prim in root.GetProperty("cborPrimitives").EnumerateArray())
        {
            string kind = prim.GetProperty("kind").GetString()!;
            string expectedHex = prim.GetProperty("expectedHex").GetString()!;
            CborValue val = kind switch
            {
                "null" => CborValue.NullValue,
                "bool" => CborValue.FromBool(prim.GetProperty("value").GetBoolean()),
                "uint" => CborValue.FromUInt(prim.GetProperty("value").GetUInt64()),
                "int" => CborValue.FromInt(prim.GetProperty("value").GetInt64()),
                "float64" => CborValue.FromFloat64(prim.GetProperty("value").GetDouble()),
                "text" => CborValue.FromText(prim.GetProperty("value").GetString()!),
                "intmap-sorted" => CborValue.FromIntMap(new Dictionary<ulong, CborValue>
                {
                    [10] = CborValue.FromText("b"),
                    [2] = CborValue.FromInt(7),
                    [0] = CborValue.TrueValue
                }),
                _ => throw new InvalidOperationException($"Unknown primitive kind {kind}")
            };

            byte[] encoded = CborCodec.Encode(val);
            Assert.Equal(expectedHex, Convert.ToHexString(encoded).ToLowerInvariant());

            CborValue decoded = CborCodec.Decode(encoded);
            Assert.Equal(expectedHex, Convert.ToHexString(CborCodec.Encode(decoded)).ToLowerInvariant());
        }

        // Framed tessel-wire/1 decode -> re-encode byte-for-byte identity
        ServerManifestMessage? parsedManifest = null;
        TelemetryTickMessage? parsedTick = null;

        foreach (JsonElement wf in root.GetProperty("wireFrames").EnumerateArray())
        {
            string expectedHex = wf.GetProperty("frameHex").GetString()!;
            byte[] raw = Convert.FromHexString(expectedHex);
            (WireMessageType type, byte[] payload) = TesselWireCodec.DecodeFrame(raw);
            Assert.Equal((WireMessageType)wf.GetProperty("msgType").GetInt32(), type);

            byte[] reEncoded = type switch
            {
                WireMessageType.ClientHello => TesselWireCodec.EncodeClientHello(TesselWireCodec.DecodeClientHello(payload)),
                WireMessageType.ServerManifest => TesselWireCodec.EncodeServerManifest(parsedManifest = TesselWireCodec.DecodeServerManifest(payload)),
                WireMessageType.SetCadence => TesselWireCodec.EncodeSetCadence(TesselWireCodec.DecodeSetCadence(payload)),
                WireMessageType.TelemetryTick => TesselWireCodec.EncodeTelemetryTick(parsedTick = TesselWireCodec.DecodeTelemetryTick(payload)),
                WireMessageType.ProcessSubscribe => TesselWireCodec.EncodeProcessSubscribe(TesselWireCodec.DecodeProcessSubscribe(payload)),
                WireMessageType.ProcessUnsubscribe => TesselWireCodec.EncodeProcessUnsubscribe(),
                WireMessageType.ProcessListTick => TesselWireCodec.EncodeProcessListTick(TesselWireCodec.DecodeProcessListTick(payload)),
                WireMessageType.SingleProcessTick => TesselWireCodec.EncodeSingleProcessTick(TesselWireCodec.DecodeSingleProcessTick(payload)),
                WireMessageType.Ping => TesselWireCodec.EncodePing(TesselWireCodec.DecodePing(payload)),
                WireMessageType.Pong => TesselWireCodec.EncodePong(TesselWireCodec.DecodePong(payload)),
                WireMessageType.Error => TesselWireCodec.EncodeError(TesselWireCodec.DecodeError(payload)),
                _ => throw new InvalidOperationException($"Unexpected wire type {type}")
            };

            Assert.Equal(expectedHex, Convert.ToHexString(reEncoded).ToLowerInvariant());
        }

        // Verify manifest + tick reassembly
        Assert.NotNull(parsedManifest);
        Assert.NotNull(parsedTick);
        SystemTelemetrySnapshot reassembled = RemoteSnapshotReassembler.Reassemble(parsedManifest!, parsedTick!);
        Assert.Equal("AMD Ryzen 9 7950X", reassembled.Cpu.Name);
        Assert.Equal(2, reassembled.Cpu.PhysicalCores.Count);
        Assert.Equal("C0", reassembled.Cpu.PhysicalCores[0].Label);
        Assert.Equal(64.0, reassembled.Memory.TotalGB, 6);
        Assert.Equal("nvme0n1", reassembled.Storage.Drives[0].Name);
        Assert.Equal("CPU Fan", reassembled.PowerCooling.Fans[0].Name);

        // Unknown integer key ignored gracefully for forward compatibility
        JsonElement compat = root.GetProperty("unknownKeyForwardCompat");
        PongMessage pong = TesselWireCodec.DecodePong(Convert.FromHexString(compat.GetProperty("payloadHex").GetString()!));
        Assert.Equal(compat.GetProperty("expectedSeq").GetUInt64(), pong.Seq);
        Assert.Equal(compat.GetProperty("expectedSentUnixMs").GetInt64(), pong.SentUnixMs);

        // Malformed CBOR and frames MUST throw CborFormatException
        foreach (JsonElement bad in root.GetProperty("invalidInputs").EnumerateArray())
        {
            string kind = bad.GetProperty("kind").GetString()!;
            byte[] bytes = Convert.FromHexString(bad.GetProperty("hex").GetString()!);
            if (kind == "cbor")
            {
                Assert.Throws<CborFormatException>(() => CborCodec.Decode(bytes));
            }
            else
            {
                Assert.Throws<CborFormatException>(() => TesselWireCodec.DecodeFrame(bytes));
            }
        }

        // Endpoint parsing
        foreach (JsonElement ep in root.GetProperty("endpointCases").EnumerateArray())
        {
            bool ok = RemoteEndpointHelpers.TryParseEndpoint(ep.GetProperty("input").GetString(), out string host, out int port);
            Assert.Equal(ep.GetProperty("valid").GetBoolean(), ok);
            if (ok)
            {
                Assert.Equal(ep.GetProperty("host").GetString(), host);
                Assert.Equal(ep.GetProperty("port").GetInt32(), port);
            }
        }

        // Backoff schedule & fingerprint normalization
        int[] expectedBackoff = root.GetProperty("reconnectBackoffMs").EnumerateArray().Select(x => x.GetInt32()).ToArray();
        for (int i = 0; i < expectedBackoff.Length; i++)
        {
            Assert.Equal(expectedBackoff[i], RemoteEndpointHelpers.ComputeReconnectBackoffMs(i));
        }

        JsonElement fp = root.GetProperty("fingerprintNormalize");
        Assert.Equal(fp.GetProperty("expected").GetString(), RemoteEndpointHelpers.NormalizeFingerprint(fp.GetProperty("input").GetString()));
        Assert.Equal(fp.GetProperty("expected").GetString(), RemoteEndpointHelpers.NormalizeFingerprint(fp.GetProperty("compactInput").GetString()));
    }

    [Fact]
    public void Conformance_PaneWorkspace_MatchesAllGoldenVectors()
    {
        using JsonDocument doc = LoadJson("conformance-tests", "pane-workspace.json");
        JsonElement root = doc.RootElement;

        Assert.Equal(PaneWorkspaceEngine.MinSplitRatio, root.GetProperty("minSplitRatio").GetDouble(), 6);
        Assert.Equal(PaneWorkspaceEngine.MaxSplitRatio, root.GetProperty("maxSplitRatio").GetDouble(), 6);
        Assert.Equal(PaneWorkspaceEngine.SplitterThickness, root.GetProperty("splitterThickness").GetDouble(), 6);
        Assert.Equal(PaneWorkspaceEngine.PaneHeaderHeight, root.GetProperty("paneHeaderHeight").GetDouble(), 6);

        foreach (JsonElement scenario in root.GetProperty("scenarios").EnumerateArray())
        {
            double w = scenario.GetProperty("viewportWidth").GetDouble();
            double h = scenario.GetProperty("viewportHeight").GetDouble();
            WorkspaceState state = WorkspaceState.CreateDefaultLocal();

            foreach (JsonElement step in scenario.GetProperty("steps").EnumerateArray())
            {
                string op = step.GetProperty("op").GetString()!;
                state = op switch
                {
                    "init" => WorkspaceState.CreateDefaultLocal(),
                    "open" => PaneWorkspaceEngine.OpenOrFocusDevice(state, step.GetProperty("deviceId").GetString()!, w, h, step.GetProperty("invertAxis").GetBoolean()),
                    "focusDir" => PaneWorkspaceEngine.FocusDirection(state, Enum.Parse<PaneDirection>(step.GetProperty("direction").GetString()!), w, h),
                    "moveStructural" => PaneWorkspaceEngine.MoveStructural(state, Enum.Parse<PaneDirection>(step.GetProperty("direction").GetString()!), w, h),
                    "resizeFocused" => PaneWorkspaceEngine.ResizeFocused(state, step.GetProperty("delta").GetDouble()),
                    "toggleMaximize" => PaneWorkspaceEngine.ToggleMaximize(state),
                    "closeFocused" => PaneWorkspaceEngine.CloseFocusedPane(state),
                    _ => throw new InvalidOperationException($"Unknown workspace op {op}")
                };

                JsonElement expected = step.GetProperty("expected");
                Assert.Equal(expected.GetProperty("focusedPaneId").GetString(), state.FocusedPaneId);
                string? expMax = expected.GetProperty("maximizedPaneId").ValueKind == JsonValueKind.Null
                    ? null
                    : expected.GetProperty("maximizedPaneId").GetString();
                Assert.Equal(expMax, state.MaximizedPaneId);
                Assert.Equal(expected.GetProperty("showPaneHeaders").GetBoolean(), state.ShowPaneHeaders);

                WorkspaceLayoutPlan plan = PaneWorkspaceEngine.ComputeLayout(state, w, h);
                JsonElement[] expPanes = expected.GetProperty("panes").EnumerateArray().ToArray();
                Assert.Equal(expPanes.Length, plan.Panes.Count);
                for (int i = 0; i < expPanes.Length; i++)
                {
                    Assert.Equal(expPanes[i].GetProperty("paneId").GetString(), plan.Panes[i].PaneId);
                    Assert.Equal(expPanes[i].GetProperty("deviceId").GetString(), plan.Panes[i].DeviceId);
                    Assert.Equal(expPanes[i].GetProperty("x").GetDouble(), plan.Panes[i].X, 3);
                    Assert.Equal(expPanes[i].GetProperty("y").GetDouble(), plan.Panes[i].Y, 3);
                    Assert.Equal(expPanes[i].GetProperty("width").GetDouble(), plan.Panes[i].Width, 3);
                    Assert.Equal(expPanes[i].GetProperty("height").GetDouble(), plan.Panes[i].Height, 3);
                    Assert.Equal(expPanes[i].GetProperty("isFocused").GetBoolean(), plan.Panes[i].IsFocused);
                    Assert.Equal(expPanes[i].GetProperty("isMaximized").GetBoolean(), plan.Panes[i].IsMaximized);
                }

                JsonElement[] expSplitters = expected.GetProperty("splitters").EnumerateArray().ToArray();
                Assert.Equal(expSplitters.Length, plan.Splitters.Count);
                for (int i = 0; i < expSplitters.Length; i++)
                {
                    Assert.Equal(expSplitters[i].GetProperty("splitId").GetString(), plan.Splitters[i].SplitId);
                    Assert.Equal(expSplitters[i].GetProperty("axis").GetString(), plan.Splitters[i].Axis.ToString());
                    Assert.Equal(expSplitters[i].GetProperty("x").GetDouble(), plan.Splitters[i].X, 3);
                    Assert.Equal(expSplitters[i].GetProperty("y").GetDouble(), plan.Splitters[i].Y, 3);
                    Assert.Equal(expSplitters[i].GetProperty("width").GetDouble(), plan.Splitters[i].Width, 3);
                    Assert.Equal(expSplitters[i].GetProperty("height").GetDouble(), plan.Splitters[i].Height, 3);
                }
            }
        }
    }

    [Fact]
    public void Conformance_AgentDeployment_MatchesAllGoldenVectors()
    {
        using JsonDocument doc = LoadJson("conformance-tests", "agent-deployment.json");
        JsonElement root = doc.RootElement;

        foreach (JsonElement c in root.GetProperty("versionUpdateCases").EnumerateArray())
        {
            Assert.Equal(
                c.GetProperty("expectedUpdateAvailable").GetBoolean(),
                AgentVersionComparer.IsUpdateAvailable(
                    c.GetProperty("agentVersion").GetString(),
                    c.GetProperty("appVersion").GetString()));
        }

        foreach (JsonElement c in root.GetProperty("assetNameCases").EnumerateArray())
        {
            string? expected = c.GetProperty("expected").ValueKind == JsonValueKind.Null
                ? null
                : c.GetProperty("expected").GetString();
            Assert.Equal(
                expected,
                RemoteAgentDeployer.BuildReleaseAssetName(
                    c.GetProperty("osKind").GetString()!,
                    c.GetProperty("arch").GetString()!,
                    c.GetProperty("version").GetString()!));
        }

        foreach (JsonElement c in root.GetProperty("statusParseCases").EnumerateArray())
        {
            ParsedAgentStatus? actual = RemoteAgentDeployer.ParseAgentStatusOutput(c.GetProperty("stdout").GetString()!);
            Assert.NotNull(actual);
            JsonElement exp = c.GetProperty("expected");
            Assert.Equal(exp.GetProperty("hostname").GetString(), actual.Hostname);
            Assert.Equal(exp.GetProperty("agentId").GetString(), actual.AgentId);
            Assert.Equal(exp.GetProperty("port").GetInt32(), actual.Port);
            Assert.Equal(exp.GetProperty("fingerprintSha256").GetString(), actual.FingerprintSha256);
            Assert.Equal(exp.GetProperty("token").GetString(), actual.Token);
        }

        foreach (JsonElement c in root.GetProperty("sha256SumsCases").EnumerateArray())
        {
            IReadOnlyDictionary<string, string> actual = RemoteAgentDeployer.ParseSha256Sums(c.GetProperty("content").GetString()!);
            foreach (JsonProperty prop in c.GetProperty("expectedEntries").EnumerateObject())
            {
                Assert.True(actual.TryGetValue(prop.Name, out string? hash));
                Assert.Equal(prop.Value.GetString(), hash);
            }
        }

        foreach (JsonElement c in root.GetProperty("authThrottleCases").EnumerateArray())
        {
            (int delayMs, bool rateLimited) = AuthThrottlePolicy.Evaluate(c.GetProperty("failureCount").GetInt32());
            Assert.Equal(c.GetProperty("expectedDelayMs").GetInt32(), delayMs);
            Assert.Equal(c.GetProperty("expectedRateLimited").GetBoolean(), rateLimited);
        }
    }

    private static CoreSample ParseCoreSample(JsonElement el) => new(
        Index: el.GetProperty("index").GetInt32(),
        Label: el.GetProperty("label").GetString()!,
        LoadPercent: el.GetProperty("loadPercent").GetDouble(),
        ClockMHz: GetNullableDouble(el, "clockMHz"),
        TemperatureC: GetNullableDouble(el, "temperatureC"),
        PowerWatts: GetNullableDouble(el, "powerWatts"));

    private static double? GetNullableDouble(JsonElement el, string prop)
    {
        if (!el.TryGetProperty(prop, out JsonElement val) || val.ValueKind == JsonValueKind.Null)
        {
            return null;
        }

        return val.GetDouble();
    }

    private static double?[]? ParseNullableDoubleArray(JsonElement el, string prop)
    {
        if (!el.TryGetProperty(prop, out JsonElement val) || val.ValueKind == JsonValueKind.Null)
        {
            return null;
        }

        return val.EnumerateArray()
            .Select(x => x.ValueKind == JsonValueKind.Null ? (double?)null : x.GetDouble())
            .ToArray();
    }

    private static void AssertRgb(JsonElement expectedArray, RgbColor actual)
    {
        int[] rgb = expectedArray.EnumerateArray().Select(x => x.GetInt32()).ToArray();
        Assert.Equal(3, rgb.Length);
        Assert.Equal((byte)rgb[0], actual.R);
        Assert.Equal((byte)rgb[1], actual.G);
        Assert.Equal((byte)rgb[2], actual.B);
    }

    private static void AssertNullableEqual(double? expected, double? actual)
    {
        if (expected is null)
        {
            Assert.Null(actual);
        }
        else
        {
            Assert.NotNull(actual);
            Assert.Equal(expected.Value, actual!.Value, 6);
        }
    }
}
