using System.IO;
using System.Text.Json;
using System.Windows;
using System.Windows.Media;
using Tessel.App.Services;
using Tessel.App.ViewModels;
using Tessel.Core;
using Xunit;

namespace Tessel.App.Tests;

/// <summary>
/// Verifies that the WPF Obsidian Telemetry theme and ViewModels remain strictly aligned with
/// <c>shared/design-tokens.json</c> and render all shared <c>shared/mock-snapshots/*.json</c> fixtures cleanly,
/// including Windows <c>--mock-snapshot</c> startup wiring.
/// </summary>
public sealed class DesignTokensAndMockSnapshotsTests
{
    private static string ResolveRepoRoot()
    {
        string? dir = AppContext.BaseDirectory;
        while (!string.IsNullOrEmpty(dir))
        {
            if (File.Exists(Path.Combine(dir, "shared", "design-tokens.json")))
            {
                return dir;
            }

            dir = Directory.GetParent(dir)?.FullName;
        }

        throw new DirectoryNotFoundException("Could not locate repository root containing shared/design-tokens.json.");
    }

    private static string ResolveSharedPath(params string[] relativeParts) =>
        Path.Combine([ResolveRepoRoot(), "shared", .. relativeParts]);

    [Fact]
    public void ObsidianThemeAndBrushes_MatchSharedDesignTokens()
    {
        StaTestHelper.Run(() =>
        {
            using JsonDocument doc = JsonDocument.Parse(File.ReadAllText(ResolveSharedPath("design-tokens.json")));
            JsonElement root = doc.RootElement;
            JsonElement palette = root.GetProperty("palette");
            JsonElement severity = root.GetProperty("severity");
            JsonElement fillAlpha = root.GetProperty("sparklineFillAlpha");

            var theme = new ResourceDictionary
            {
                Source = new Uri("pack://application:,,,/Tessel;component/Themes/ObsidianTheme.xaml", UriKind.Absolute)
            };

            AssertThemeColor(theme, "CanvasColor", palette.GetProperty("canvas").GetString()!);
            AssertThemeColor(theme, "CardSurfaceColor", palette.GetProperty("cardSurface").GetString()!);
            AssertThemeColor(theme, "SecondarySurfaceColor", palette.GetProperty("secondarySurface").GetString()!);
            AssertThemeColor(theme, "ElevatedSurfaceColor", palette.GetProperty("elevatedSurface").GetString()!);
            AssertThemeColor(theme, "HairlineBorderColor", palette.GetProperty("hairlineBorder").GetString()!);
            AssertThemeColor(theme, "ActiveBorderColor", palette.GetProperty("activeBorder").GetString()!);
            AssertThemeColor(theme, "PrimaryTextColor", palette.GetProperty("primaryText").GetString()!);
            AssertThemeColor(theme, "SecondaryTextColor", palette.GetProperty("secondaryText").GetString()!);
            AssertThemeColor(theme, "MutedTextColor", palette.GetProperty("mutedText").GetString()!);

            AssertThemeColor(theme, "SeverityUnknownColor", severity.GetProperty("unknown").GetString()!);
            AssertThemeColor(theme, "SeverityNominalColor", severity.GetProperty("nominal").GetString()!);
            AssertThemeColor(theme, "SeverityWarmColor", severity.GetProperty("warm").GetString()!);
            AssertThemeColor(theme, "SeverityHotColor", severity.GetProperty("hot").GetString()!);
            AssertThemeColor(theme, "SecondaryAccentColor", severity.GetProperty("secondaryAccent").GetString()!);
            AssertThemeColor(theme, "EmeraldAccentColor", severity.GetProperty("emeraldAccent").GetString()!);

            // Verify ObsidianBrushes match shared severity tokens and fill alpha specification
            AssertBrushColor(ObsidianBrushes.Unknown, severity.GetProperty("unknown").GetString()!);
            AssertBrushColor(ObsidianBrushes.Nominal, severity.GetProperty("nominal").GetString()!);
            AssertBrushColor(ObsidianBrushes.Warm, severity.GetProperty("warm").GetString()!);
            AssertBrushColor(ObsidianBrushes.Hot, severity.GetProperty("hot").GetString()!);

            byte expectedBrushAlpha = Convert.ToByte(fillAlpha.GetProperty("brushSeverityAlphaHex").GetString()!, 16);
            byte expectedUnknownAlpha = Convert.ToByte(fillAlpha.GetProperty("brushUnknownAlphaHex").GetString()!, 16);
            Assert.Equal(expectedBrushAlpha, ObsidianBrushes.NominalFill.Color.A);
            Assert.Equal(expectedBrushAlpha, ObsidianBrushes.WarmFill.Color.A);
            Assert.Equal(expectedBrushAlpha, ObsidianBrushes.HotFill.Color.A);
            Assert.Equal(expectedUnknownAlpha, ObsidianBrushes.UnknownFill.Color.A);
        });
    }

    [Theory]
    [InlineData("nominal-desktop.json", 6, false, "128.4 W")]
    [InlineData("peak-npu-load.json", 7, true, "Shared (APU)")]
    [InlineData("missing-sensors.json", 6, false, "—")]
    [InlineData("apple-silicon-unified.json", 7, false, "14.6 W")]
    public void DashboardViewModel_RendersAllSharedMockSnapshotsCleanly(
        string fileName,
        int expectedTileCount,
        bool expectedSharedApuPower,
        string expectedGpuPowerText)
    {
        StaTestHelper.Run(() =>
        {
            MockSnapshotFixture fixture = MockSnapshotLoader.Load(ResolveSharedPath("mock-snapshots", fileName));

            using var telemetry = new StaticMockTelemetryProvider(fixture.Snapshot);
            using var procProvider = new StaticMockProcessTelemetryProvider(fixture.Processes);
            var settings = new InMemorySettingsStore(new AppSettings { WindowWidth = 1240, WindowHeight = 780 });
            using var vm = new DashboardViewModel(telemetry, procProvider, settings, autoStartPolling: false);

            vm.SampleOnceAsync().GetAwaiter().GetResult();

            Assert.Equal(expectedTileCount == 7, vm.HasNpu);
            Assert.Equal(expectedTileCount, vm.CurrentPackingPlan.Placements.Count);
            Assert.Equal(expectedGpuPowerText, vm.GpuPowerText);
            Assert.Equal(expectedSharedApuPower, fixture.Snapshot.Gpu.IsSharedPackagePower);
        });
    }

    [Fact]
    public void AppTryCreateMockProviders_WiresMockSnapshotCliAndDegradesSafelyOnInvalidInput()
    {
        StaTestHelper.Run(() =>
        {
            bool created = App.TryCreateMockProviders(
                ["--mock-snapshot", "peak-npu-load"],
                out ITelemetryProvider? telemetry,
                out IProcessTelemetryProvider? processProvider);

            Assert.True(created);
            Assert.IsType<StaticMockTelemetryProvider>(telemetry);
            Assert.IsType<StaticMockProcessTelemetryProvider>(processProvider);

            using (telemetry)
            using (processProvider)
            {
                var settings = new InMemorySettingsStore(new AppSettings { WindowWidth = 1240, WindowHeight = 780 });
                using var vm = new DashboardViewModel(telemetry!, processProvider!, settings, autoStartPolling: false);

                vm.SampleOnceAsync().GetAwaiter().GetResult();
                Assert.True(vm.HasNpu);
                Assert.Equal(7, vm.CurrentPackingPlan.Placements.Count);
                Assert.Equal("Shared (APU)", vm.GpuPowerText);

                vm.OpenProcessPickerAsync().GetAwaiter().GetResult();
                Assert.Equal(2, vm.ProcessPicker.FilteredProcesses.Count);

                // Verify single-process lookup returns matching entry and marks unknown PID as exited
                ProcessMetricsSnapshot? known = processProvider!.SampleSingleProcessAsync(4100, null).GetAwaiter().GetResult();
                Assert.NotNull(known);
                Assert.Equal("llm-runner", known!.Name);

                ProcessMetricsSnapshot? missing = processProvider.SampleSingleProcessAsync(999999, known).GetAwaiter().GetResult();
                Assert.NotNull(missing);
                Assert.True(missing!.IsExited);
            }

            // Missing or unknown fixture must degrade cleanly to false so startup falls back to live providers
            Assert.False(App.TryCreateMockProviders(
                ["--mock-snapshot", "nonexistent-fixture"],
                out ITelemetryProvider? fallbackTelemetry,
                out IProcessTelemetryProvider? fallbackProcess));
            Assert.Null(fallbackTelemetry);
            Assert.Null(fallbackProcess);

            Assert.False(App.TryCreateMockProviders(
                Array.Empty<string>(),
                out ITelemetryProvider? emptyTelemetry,
                out IProcessTelemetryProvider? emptyProcess));
            Assert.Null(emptyTelemetry);
            Assert.Null(emptyProcess);
        });
    }

    [Fact]
    public void PublicReadmeAndRenderedScreenshots_ExistAndHaveValidPngHeaders()
    {
        string repoRoot = ResolveRepoRoot();
        string readmePath = Path.Combine(repoRoot, "README.md");
        Assert.True(File.Exists(readmePath), "Root README.md must exist.");
        string readme = File.ReadAllText(readmePath);

        string[] expectedScreenshots =
        [
            "docs/screenshots/dashboard-wide.png",
            "docs/screenshots/dashboard-npu-load.png",
            "docs/screenshots/ministrip.png",
            "docs/screenshots/process-picker.png"
        ];

        byte[] pngMagic = [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A];

        foreach (string relativePath in expectedScreenshots)
        {
            Assert.Contains(relativePath, readme, StringComparison.Ordinal);

            string fullPath = Path.Combine(repoRoot, relativePath.Replace('/', Path.DirectorySeparatorChar));
            Assert.True(File.Exists(fullPath), $"Expected screenshot missing: {relativePath}");

            byte[] header = new byte[8];
            using FileStream fs = File.OpenRead(fullPath);
            Assert.True(fs.Length > 1024, $"Screenshot appears unexpectedly small: {relativePath}");
            Assert.Equal(8, fs.Read(header, 0, header.Length));
            Assert.Equal(pngMagic, header);
        }
    }

    private static void AssertThemeColor(ResourceDictionary theme, string key, string expectedHex)
    {
        Color actual = Assert.IsType<Color>(theme[key]);
        Color expected = (Color)ColorConverter.ConvertFromString(expectedHex);
        Assert.Equal(expected, actual);
    }

    private static void AssertBrushColor(SolidColorBrush brush, string expectedHex)
    {
        Color expected = (Color)ColorConverter.ConvertFromString(expectedHex);
        Assert.Equal(expected, brush.Color);
    }
}
