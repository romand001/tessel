using System.IO;
using System.Windows;
using Tessel.App.Services;
using Tessel.App.ViewModels;
using Tessel.Core;

namespace Tessel.App.Tests;

/// <summary>
/// Tests for <see cref="SettingsStore"/> JSON persistence/corruption recovery,
/// non-minimized <see cref="MainWindow"/> bounds persistence, and defensive non-elevated
/// smoke execution of Windows hardware and process telemetry providers.
/// </summary>
public sealed class SettingsAndProviderSmokeTests
{
    [Fact]
    public void SettingsStore_DefaultAndOneArgConstructors_UseExpectedPathsAndIsolation()
    {
        var defaultStore = new SettingsStore();
        Assert.EndsWith(
            Path.Combine("Tessel", "settings.json"),
            defaultStore.FilePath,
            StringComparison.OrdinalIgnoreCase);
        Assert.NotNull(defaultStore.LegacyFallbackFilePath);
        Assert.EndsWith(
            Path.Combine("TaskMan", "settings.json"),
            defaultStore.LegacyFallbackFilePath,
            StringComparison.OrdinalIgnoreCase);

        string customPath = Path.Combine(Path.GetTempPath(), $"Tessel.Isolated.{Guid.NewGuid():N}", "settings.json");
        var isolatedStore = new SettingsStore(customPath);
        Assert.Equal(Path.GetFullPath(customPath), isolatedStore.FilePath);
        Assert.Null(isolatedStore.LegacyFallbackFilePath);
    }

    [Fact]
    public void SettingsStore_MigratesValidLegacySettingsOnce_WithoutModifyingOrDeletingLegacy()
    {
        string tempDir = Path.Combine(Path.GetTempPath(), $"Tessel.MigrationTests.{Guid.NewGuid():N}");
        string primaryPath = Path.Combine(tempDir, "Tessel", "settings.json");
        string legacyPath = Path.Combine(tempDir, "TaskMan", "settings.json");

        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(legacyPath)!);
            const string legacyJson = """
                {
                  "WindowLeft": 150,
                  "WindowTop": 110,
                  "WindowWidth": 1120,
                  "WindowHeight": 710,
                  "AlwaysOnTop": true,
                  "SamplingIntervalMs": 500,
                  "CoreDisplayMode": "Logical"
                }
                """;
            File.WriteAllText(legacyPath, legacyJson);

            var store = new SettingsStore(primaryPath, legacyPath);
            AppSettings migrated = store.Load();

            Assert.Equal(150, migrated.WindowLeft);
            Assert.Equal(110, migrated.WindowTop);
            Assert.Equal(1120, migrated.WindowWidth);
            Assert.Equal(710, migrated.WindowHeight);
            Assert.True(migrated.AlwaysOnTop);
            Assert.Equal(500, migrated.SamplingIntervalMs);
            Assert.Equal(CoreDisplayMode.Logical, migrated.CoreDisplayMode);

            // One-time write-through created primary without deleting or altering legacy
            Assert.True(File.Exists(primaryPath));
            Assert.True(File.Exists(legacyPath));
            Assert.Equal(legacyJson, File.ReadAllText(legacyPath));

            // Subsequent loads read primary exclusively even if legacy changes
            File.WriteAllText(legacyPath, """
                {
                  "WindowWidth": 640,
                  "WindowHeight": 480,
                  "AlwaysOnTop": false,
                  "SamplingIntervalMs": 2000,
                  "CoreDisplayMode": "Physical"
                }
                """);

            AppSettings secondLoad = store.Load();
            Assert.True(secondLoad.AlwaysOnTop);
            Assert.Equal(500, secondLoad.SamplingIntervalMs);
            Assert.Equal(CoreDisplayMode.Logical, secondLoad.CoreDisplayMode);
            Assert.Equal(1120, secondLoad.WindowWidth);
        }
        finally
        {
            if (Directory.Exists(tempDir))
            {
                Directory.Delete(tempDir, recursive: true);
            }
        }
    }

    [Fact]
    public void SettingsStore_WhenPrimaryExists_IgnoresLegacyEvenIfPrimaryIsCorrupt()
    {
        string tempDir = Path.Combine(Path.GetTempPath(), $"Tessel.PrimaryPrecedence.{Guid.NewGuid():N}");
        string primaryPath = Path.Combine(tempDir, "Tessel", "settings.json");
        string legacyPath = Path.Combine(tempDir, "TaskMan", "settings.json");

        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(primaryPath)!);
            Directory.CreateDirectory(Path.GetDirectoryName(legacyPath)!);

            File.WriteAllText(legacyPath, """
                {
                  "AlwaysOnTop": true,
                  "SamplingIntervalMs": 500,
                  "CoreDisplayMode": "Logical"
                }
                """);
            File.WriteAllText(primaryPath, """
                {
                  "AlwaysOnTop": false,
                  "SamplingIntervalMs": 2000,
                  "CoreDisplayMode": "Physical"
                }
                """);

            var store = new SettingsStore(primaryPath, legacyPath);
            AppSettings loaded = store.Load();
            Assert.False(loaded.AlwaysOnTop);
            Assert.Equal(2000, loaded.SamplingIntervalMs);
            Assert.Equal(CoreDisplayMode.Physical, loaded.CoreDisplayMode);

            // Corrupt primary still ignores legacy and degrades to defaults
            File.WriteAllText(primaryPath, "{ invalid-json");
            AppSettings corruptPrimary = store.Load();
            Assert.False(corruptPrimary.AlwaysOnTop);
            Assert.Equal(AppSettings.DefaultIntervalMs, corruptPrimary.SamplingIntervalMs);
            Assert.Equal(CoreDisplayMode.Physical, corruptPrimary.CoreDisplayMode);
        }
        finally
        {
            if (Directory.Exists(tempDir))
            {
                Directory.Delete(tempDir, recursive: true);
            }
        }
    }

    [Theory]
    [InlineData("{ broken-json !!!")]
    [InlineData("   ")]
    [InlineData("")]
    public void SettingsStore_WhenLegacyIsCorruptOrEmpty_ReturnsDefaultsWithoutWritingPrimary(string legacyContent)
    {
        string tempDir = Path.Combine(Path.GetTempPath(), $"Tessel.CorruptLegacy.{Guid.NewGuid():N}");
        string primaryPath = Path.Combine(tempDir, "Tessel", "settings.json");
        string legacyPath = Path.Combine(tempDir, "TaskMan", "settings.json");

        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(legacyPath)!);
            File.WriteAllText(legacyPath, legacyContent);

            var store = new SettingsStore(primaryPath, legacyPath);
            AppSettings loaded = store.Load();

            Assert.Equal(AppSettings.DefaultIntervalMs, loaded.SamplingIntervalMs);
            Assert.Equal(CoreDisplayMode.Physical, loaded.CoreDisplayMode);
            Assert.False(loaded.AlwaysOnTop);
            Assert.False(File.Exists(primaryPath));
            Assert.True(File.Exists(legacyPath));
        }
        finally
        {
            if (Directory.Exists(tempDir))
            {
                Directory.Delete(tempDir, recursive: true);
            }
        }
    }

    [Fact]
    public void SettingsStore_RoundTripsNormalizedSettingsAndRecoversFromCorruptJson()
    {
        string tempDir = Path.Combine(Path.GetTempPath(), $"Tessel.SettingsTests.{Guid.NewGuid():N}");
        string filePath = Path.Combine(tempDir, "settings.json");

        try
        {
            var store = new SettingsStore(filePath);

            // Missing file returns defaults
            AppSettings initial = store.Load();
            Assert.Equal(AppSettings.DefaultIntervalMs, initial.SamplingIntervalMs);
            Assert.Equal(CoreDisplayMode.Physical, initial.CoreDisplayMode);

            // Save custom settings and verify round-trip
            var custom = new AppSettings
            {
                WindowLeft = 120,
                WindowTop = 90,
                WindowWidth = 980,
                WindowHeight = 680,
                AlwaysOnTop = true,
                SamplingIntervalMs = 500,
                CoreDisplayMode = CoreDisplayMode.Logical
            };
            store.Save(custom);

            AppSettings reloaded = store.Load();
            Assert.Equal(120, reloaded.WindowLeft);
            Assert.Equal(90, reloaded.WindowTop);
            Assert.Equal(980, reloaded.WindowWidth);
            Assert.Equal(680, reloaded.WindowHeight);
            Assert.True(reloaded.AlwaysOnTop);
            Assert.Equal(500, reloaded.SamplingIntervalMs);
            Assert.Equal(CoreDisplayMode.Logical, reloaded.CoreDisplayMode);

            // Corrupt JSON falls back cleanly to defaults without throwing
            File.WriteAllText(filePath, "{ invalid-json ::: !!!");
            AppSettings recovered = store.Load();
            Assert.Equal(AppSettings.DefaultIntervalMs, recovered.SamplingIntervalMs);
            Assert.Equal(CoreDisplayMode.Physical, recovered.CoreDisplayMode);
            Assert.False(recovered.AlwaysOnTop);
        }
        finally
        {
            if (Directory.Exists(tempDir))
            {
                Directory.Delete(tempDir, recursive: true);
            }
        }
    }

    [Fact]
    public void MainWindow_ClosingWhileMinimized_PreservesNormalBoundsInsteadOfMinimizedCoordinates()
    {
        string tempDir = Path.Combine(Path.GetTempPath(), $"Tessel.BoundsTests.{Guid.NewGuid():N}");
        string filePath = Path.Combine(tempDir, "settings.json");

        try
        {
            var store = new SettingsStore(filePath);
            store.Save(new AppSettings
            {
                WindowLeft = 140,
                WindowTop = 100,
                WindowWidth = 960,
                WindowHeight = 640,
                SamplingIntervalMs = 1000
            });

            StaTestHelper.Run(() =>
            {
                using var vm = new DashboardViewModel(
                    new FakeTelemetryProvider(),
                    new FakeProcessTelemetryProvider(),
                    store,
                    autoStartPolling: false);

                var window = new MainWindow(vm);
                try
                {
                    window.Measure(new Size(960, 640));
                    window.Arrange(new Rect(0, 0, 960, 640));
                    window.UpdateLayout();

                    // Simulate minimizing before closing
                    window.WindowState = WindowState.Minimized;
                }
                finally
                {
                    window.Close();
                }
            });

            AppSettings persisted = store.Load();
            Assert.Equal(960, persisted.WindowWidth);
            Assert.Equal(640, persisted.WindowHeight);
            Assert.True(persisted.WindowWidth >= WindowBoundsClamper.MinWidth);
            Assert.True(persisted.WindowHeight >= WindowBoundsClamper.MinHeight);
            Assert.NotNull(persisted.WindowLeft);
            Assert.NotNull(persisted.WindowTop);
        }
        finally
        {
            if (Directory.Exists(tempDir))
            {
                Directory.Delete(tempDir, recursive: true);
            }
        }
    }

    [Fact]
    public async Task NativeAndHardwareTelemetryProviders_DegradeSafelyWithoutElevation()
    {
        using var native = new NativeWindowsTelemetryProvider();
        NativeTelemetrySnapshot nativeSnap = await native.SampleAsync();

        Assert.True(nativeSnap.PhysicalCoreCount >= 1);
        Assert.True(nativeSnap.LogicalThreadCount >= nativeSnap.PhysicalCoreCount);
        Assert.Equal(nativeSnap.LogicalThreadCount, nativeSnap.LogicalThreads.Count);
        Assert.True(nativeSnap.Memory.TotalGB > 0);
        Assert.NotNull(nativeSnap.StorageDrives);
        Assert.NotNull(nativeSnap.Network);
        Assert.NotNull(nativeSnap.Npu);

        using var lhm = new LibreHardwareMonitorProvider();
        LibreHardwareSnapshot lhmSnap = lhm.Sample();
        Assert.NotNull(lhmSnap);
        Assert.NotNull(lhmSnap.Temperatures);
        Assert.NotNull(lhmSnap.Fans);
        Assert.NotNull(lhmSnap.StorageTemperatures);

        using var composite = new CompositeTelemetryProvider();
        SystemTelemetrySnapshot snapshot = await composite.SampleAsync();
        Assert.NotNull(snapshot);
        Assert.NotNull(snapshot.Cpu);
        Assert.NotNull(snapshot.Gpu);
        Assert.NotNull(snapshot.Memory);
        Assert.NotNull(snapshot.Storage);
        Assert.NotNull(snapshot.Network);
        Assert.NotNull(snapshot.PowerCooling);
        Assert.NotNull(snapshot.Npu);
    }

    [Fact]
    public async Task ProcessTelemetryProvider_SamplesCurrentProcessAndDetectsExitedPidWithoutElevation()
    {
        using var provider = new ProcessTelemetryProvider();

        IReadOnlyList<ProcessMetricsSnapshot> processes = await provider.SampleProcessesAsync();
        Assert.NotEmpty(processes);

        int currentPid = Environment.ProcessId;
        ProcessMetricsSnapshot? self = processes.FirstOrDefault(p => p.Pid == currentPid);
        Assert.NotNull(self);
        Assert.True(self.WorkingSetBytes > 0);
        Assert.True(self.ThreadCount > 0);

        ProcessMetricsSnapshot? refreshedSelf = await provider.SampleSingleProcessAsync(currentPid, self);
        Assert.NotNull(refreshedSelf);
        Assert.False(refreshedSelf.IsExited);
        Assert.Equal(currentPid, refreshedSelf.Pid);

        // Non-existent PID with lastKnown returns frozen IsExited = true snapshot
        ProcessMetricsSnapshot? exited = await provider.SampleSingleProcessAsync(int.MaxValue - 1, self);
        Assert.NotNull(exited);
        Assert.True(exited.IsExited);
        Assert.Equal(self.WorkingSetBytes, exited.WorkingSetBytes);

        // Non-existent PID with null lastKnown returns null
        ProcessMetricsSnapshot? missing = await provider.SampleSingleProcessAsync(int.MaxValue - 1, null);
        Assert.Null(missing);
    }
}
