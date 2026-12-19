using LibreHardwareMonitor.Hardware;
using Tessel.App.Services;
using Tessel.App.ViewModels;
using Tessel.Core;
using Xunit;

namespace Tessel.App.Tests;

public sealed class ApuTelemetryAndTooltipTests
{
    [Fact]
    public void ExtractSnapshotFromHardware_RoutesRyzenSmuPerCorePowerAndPrefersPrimaryCoreClocks()
    {
        var cpuHardware = new FakeHardware(
            "AMD Ryzen AI 9 HX PRO 370 w/ Radeon 890M",
            HardwareType.Cpu,
            [
                new FakeSensor("Package", SensorType.Power, 18.4f),
                new FakeSensor("CPU Cores", SensorType.Power, 9.2f),
                new FakeSensor("Core #1 (SMU)", SensorType.Power, 1.8f),
                new FakeSensor("Core #2 (SMU)", SensorType.Power, 2.6f),
                new FakeSensor("Core (Tctl/Tdie)", SensorType.Temperature, 57.5f),
                new FakeSensor("Cores (Average)", SensorType.Clock, 1200f),
                new FakeSensor("Cores (Average Effective)", SensorType.Clock, 450f),
                new FakeSensor("Core #1", SensorType.Clock, 4400f),
                new FakeSensor("Core #1 (Effective)", SensorType.Clock, 600f),
                new FakeSensor("Core #2", SensorType.Clock, 4600f),
                new FakeSensor("Core #2 (Effective)", SensorType.Clock, 500f),
            ]);

        var gpuHardware = new FakeHardware(
            "AMD Radeon(TM) 890M Graphics",
            HardwareType.GpuAmd,
            [
                new FakeSensor("GPU Core", SensorType.Clock, 666f),
                new FakeSensor("GPU VR SoC", SensorType.Temperature, 50f),
                new FakeSensor("GPU Core", SensorType.Load, 5f),
                new FakeSensor("GPU Core", SensorType.Power, 0f),
            ]);

        LibreHardwareSnapshot snapshot = LibreHardwareMonitorProvider.ExtractSnapshotFromHardware([cpuHardware, gpuHardware]);

        Assert.Equal(18.4, snapshot.CpuPackagePowerWatts!.Value, precision: 2);
        Assert.Equal(57.5, snapshot.CpuPackageTempC!.Value, precision: 2);
        Assert.Empty(snapshot.CpuCoreTempsC);

        // Only indexed Core #1/#2 (SMU) power sensors are mapped; aggregate "CPU Cores" is not treated as a core tile
        Assert.Equal(2, snapshot.CpuCorePowersWatts.Count);
        Assert.Equal(1.8, snapshot.CpuCorePowersWatts[0]!.Value, precision: 2);
        Assert.Equal(2.6, snapshot.CpuCorePowersWatts[1]!.Value, precision: 2);

        // Average and per-core clocks use primary Core #N readings, never diluted by Effective or Cores (Average)
        Assert.Equal(4500.0, snapshot.CpuClockMHz!.Value, precision: 1);
        Assert.Equal(2, snapshot.CpuCoreClocksMHz.Count);
        Assert.Equal(4400.0, snapshot.CpuCoreClocksMHz[0]!.Value, precision: 1);
        Assert.Equal(4600.0, snapshot.CpuCoreClocksMHz[1]!.Value, precision: 1);

        // Zero-watt integrated GPU power degrades to null while other GPU metrics remain live
        Assert.Equal("AMD Radeon(TM) 890M Graphics", snapshot.GpuName);
        Assert.Null(snapshot.GpuPowerWatts);
        Assert.Equal(50.0, snapshot.GpuTempC!.Value, precision: 1);
        Assert.Equal(666.0, snapshot.GpuCoreClockMHz!.Value, precision: 1);
    }

    [Fact]
    public void ExtractSnapshotFromHardware_FallsBackToEffectiveClocksAndIsolatesPerCorePowerFromPackageFallback()
    {
        var cpuHardware = new FakeHardware(
            "AMD Ryzen AI 9 HX PRO 370 w/ Radeon 890M",
            HardwareType.Cpu,
            [
                new FakeSensor("Package", SensorType.Power, 0f),
                new FakeSensor("Core #1 (SMU)", SensorType.Power, 1.5f),
                new FakeSensor("Core #1", SensorType.Clock, null),
                new FakeSensor("Core #1 (Effective)", SensorType.Clock, 1850f),
            ]);

        LibreHardwareSnapshot snapshot = LibreHardwareMonitorProvider.ExtractSnapshotFromHardware([cpuHardware]);

        // Per-core SMU power must not leak into aggregate Package power
        Assert.Null(snapshot.CpuPackagePowerWatts);
        Assert.Single(snapshot.CpuCorePowersWatts);
        Assert.Equal(1.5, snapshot.CpuCorePowersWatts[0]!.Value, precision: 2);

        // Effective clock is used as fallback when primary Core #1 clock is null
        Assert.Equal(1850.0, snapshot.CpuClockMHz!.Value, precision: 1);
        Assert.Equal(1850.0, snapshot.CpuCoreClocksMHz[0]!.Value, precision: 1);
    }

    [Fact]
    public void CompositeTelemetryProvider_MergeSnapshots_FlagsSharedApuPowerOnlyForIntegratedGpuWithActiveCpuPackagePower()
    {
        NativeTelemetrySnapshot native = CreateNativeSnapshot();

        var elevatedApuLhm = CreateLhmSnapshot(cpuPackagePowerW: 22.5, gpuName: "AMD Radeon(TM) 890M Graphics", gpuPowerW: null, corePowers: [1.8, 2.4]);
        SystemTelemetrySnapshot elevatedApu = CompositeTelemetryProvider.MergeSnapshots(native, elevatedApuLhm);
        Assert.True(elevatedApu.Gpu.IsSharedPackagePower);
        Assert.Null(elevatedApu.Gpu.PowerWatts);
        Assert.Equal(1.8, elevatedApu.Cpu.PhysicalCores[0].PowerWatts!.Value, precision: 2);
        Assert.Equal(2.4, elevatedApu.Cpu.PhysicalCores[1].PowerWatts!.Value, precision: 2);
        Assert.Equal(1.8, elevatedApu.Cpu.LogicalThreads[0].PowerWatts!.Value, precision: 2);
        Assert.Equal(1.8, elevatedApu.Cpu.LogicalThreads[1].PowerWatts!.Value, precision: 2);

        // Non-elevated session (CPU package power also null) must not claim shared APU power
        var nonElevatedApuLhm = CreateLhmSnapshot(cpuPackagePowerW: null, gpuName: "AMD Radeon(TM) 890M Graphics", gpuPowerW: null, corePowers: []);
        SystemTelemetrySnapshot nonElevatedApu = CompositeTelemetryProvider.MergeSnapshots(native, nonElevatedApuLhm);
        Assert.False(nonElevatedApu.Gpu.IsSharedPackagePower);

        // Discrete GPU with missing power must not be labeled as shared APU power
        var discreteLhm = CreateLhmSnapshot(cpuPackagePowerW: 45.0, gpuName: "NVIDIA GeForce RTX 4090", gpuPowerW: null, corePowers: []);
        SystemTelemetrySnapshot discrete = CompositeTelemetryProvider.MergeSnapshots(native, discreteLhm);
        Assert.False(discrete.Gpu.IsSharedPackagePower);
    }

    [Fact]
    public void DashboardViewModel_RendersSharedApuLabelsAndAdaptiveCoreTooltips()
    {
        StaTestHelper.Run(() =>
        {
            SystemTelemetrySnapshot apuSnapshot = TelemetryFixtures.CreateSnapshot(cpuPowerWatts: 19.6) with
            {
                Cpu = TelemetryFixtures.CreateSnapshot().Cpu with
                {
                    PowerWatts = 19.6,
                    PhysicalCores =
                    [
                        new CoreSample(0, "C0", 48.0, 4300.0, TemperatureC: null, PowerWatts: 2.1),
                        new CoreSample(1, "C1", 22.0, 3900.0, TemperatureC: 62.0, PowerWatts: null),
                    ],
                    LogicalThreads =
                    [
                        new CoreSample(0, "T0", 48.0, 4300.0, TemperatureC: null, PowerWatts: 2.1),
                        new CoreSample(1, "T1", 22.0, 3900.0, TemperatureC: 62.0, PowerWatts: null),
                    ],
                    PhysicalCoreCount = 2,
                    LogicalThreadCount = 2
                },
                Gpu = TelemetryFixtures.CreateSnapshot().Gpu with
                {
                    Name = "AMD Radeon(TM) 890M Graphics",
                    PowerWatts = null,
                    IsSharedPackagePower = true
                },
                PowerCooling = TelemetryFixtures.CreateSnapshot().PowerCooling with
                {
                    CpuPowerWatts = 19.6,
                    GpuPowerWatts = null
                }
            };

            using var vm = new DashboardViewModel(
                new FakeTelemetryProvider(() => apuSnapshot),
                new FakeProcessTelemetryProvider(),
                new InMemorySettingsStore(),
                autoStartPolling: false);

            vm.SampleOnceAsync().GetAwaiter().GetResult();

            Assert.Equal("Shared (APU)", vm.GpuPowerText);
            Assert.Equal("APU", vm.PowerGpuText);
            Assert.Contains("Shared with CPU Package (19.6 W)", vm.GpuTileTooltip);
            Assert.Contains("Shared with CPU Package (19.6 W)", vm.ThermalsPowerTileTooltip);

            Assert.Equal(2, vm.CoreTiles.Count);
            Assert.Contains("Power: 2.1 W", vm.CoreTiles[0].TooltipText);
            Assert.DoesNotContain("Temp:", vm.CoreTiles[0].TooltipText);
            Assert.Contains("Temp: 62°C", vm.CoreTiles[1].TooltipText);
            Assert.DoesNotContain("Power:", vm.CoreTiles[1].TooltipText);
        });
    }

    [Fact]
    public void DashboardViewModel_DegradesDiscreteMissingGpuPowerToDash()
    {
        StaTestHelper.Run(() =>
        {
            SystemTelemetrySnapshot discreteSnapshot = TelemetryFixtures.CreateSnapshot(cpuPowerWatts: 35.0) with
            {
                Gpu = TelemetryFixtures.CreateSnapshot().Gpu with
                {
                    Name = "NVIDIA GeForce RTX 4090",
                    PowerWatts = null,
                    IsSharedPackagePower = false
                },
                PowerCooling = TelemetryFixtures.CreateSnapshot().PowerCooling with
                {
                    CpuPowerWatts = 35.0,
                    GpuPowerWatts = null
                }
            };

            using var vm = new DashboardViewModel(
                new FakeTelemetryProvider(() => discreteSnapshot),
                new FakeProcessTelemetryProvider(),
                new InMemorySettingsStore(),
                autoStartPolling: false);

            vm.SampleOnceAsync().GetAwaiter().GetResult();

            Assert.Equal("—", vm.GpuPowerText);
            Assert.Equal("—", vm.PowerGpuText);
            Assert.DoesNotContain("Shared with CPU Package", vm.GpuTileTooltip);
        });
    }

    private static NativeTelemetrySnapshot CreateNativeSnapshot()
    {
        return new NativeTelemetrySnapshot(
            TimestampUtc: DateTimeOffset.UtcNow,
            Uptime: TimeSpan.FromHours(1),
            ProcessCount: 100,
            ThreadCount: 1500,
            IsElevated: true,
            CpuName: "AMD Ryzen AI 9 HX PRO 370 w/ Radeon 890M",
            CpuTotalLoadPercent: 25.0,
            CpuClockMHz: 3200.0,
            PhysicalCoreCount: 2,
            LogicalThreadCount: 4,
            LogicalThreads:
            [
                new CoreSample(0, "T0", 20.0, null, null),
                new CoreSample(1, "T1", 30.0, null, null),
                new CoreSample(2, "T2", 15.0, null, null),
                new CoreSample(3, "T3", 35.0, null, null),
            ],
            Memory: new MemoryTelemetry(16.0, 32.0, 16.0, 18.0, 36.0, 4.0, 50.0),
            StorageTotalReadBytesPerSec: 0,
            StorageTotalWriteBytesPerSec: 0,
            StorageMaxActivePercent: 1.0,
            StorageDrives: Array.Empty<NativeStorageDriveSample>(),
            Network: new NetworkTelemetry("Wi-Fi", 0, 0, "1 Gbps", true),
            Battery: new BatteryTelemetry(true, 80.0, 12.0, false, "Discharging"),
            Npu: new NpuTelemetry(true, "NPU Compute Accelerator Device", 0.0),
            NativeGpuUtilizationPercent: 5.0,
            NativeGpuDedicatedUsedMB: 1200.0,
            NativeGpuSharedUsedMB: 200.0);
    }

    private static LibreHardwareSnapshot CreateLhmSnapshot(
        double? cpuPackagePowerW,
        string gpuName,
        double? gpuPowerW,
        IReadOnlyList<double?> corePowers)
    {
        return new LibreHardwareSnapshot(
            HasHardwareSensors: true,
            CpuName: "AMD Ryzen AI 9 HX PRO 370 w/ Radeon 890M",
            CpuPackageTempC: 56.0,
            CpuPackagePowerWatts: cpuPackagePowerW,
            CpuClockMHz: 4200.0,
            CpuLoadPercent: 25.0,
            CpuCoreClocksMHz: [4100.0, 4300.0],
            CpuCoreTempsC: Array.Empty<double?>(),
            CpuCorePowersWatts: corePowers,
            GpuName: gpuName,
            GpuUtilizationPercent: 5.0,
            GpuCoreClockMHz: 666.0,
            GpuTempC: 50.0,
            GpuHotspotTempC: null,
            GpuPowerWatts: gpuPowerW,
            GpuVramUsedMB: 1200.0,
            GpuVramTotalMB: 8192.0,
            GpuSharedMemoryUsedMB: 200.0,
            StorageTemperatures: Array.Empty<LhmStorageTemperature>(),
            Fans: Array.Empty<FanReading>(),
            Temperatures: [new TemperatureReading("CPU", "Core (Tctl/Tdie)", 56.0)],
            Battery: null);
    }

    private sealed class FakeHardware : IHardware
    {
        public FakeHardware(string name, HardwareType hardwareType, ISensor[] sensors)
        {
            Name = name;
            HardwareType = hardwareType;
            Sensors = sensors;
        }

        public string Name { get; set; }
        public HardwareType HardwareType { get; }
        public Identifier Identifier => new("fake", HardwareType.ToString().ToLowerInvariant());
        public IHardware? Parent => null;
        public IDictionary<string, string> Properties => new Dictionary<string, string>();
        public ISensor[] Sensors { get; }
        public IHardware[] SubHardware => Array.Empty<IHardware>();

        public event SensorEventHandler? SensorAdded { add { } remove { } }
        public event SensorEventHandler? SensorRemoved { add { } remove { } }

        public void Accept(IVisitor visitor) => visitor.VisitHardware(this);
        public string GetReport() => string.Empty;
        public void Traverse(IVisitor visitor) { }
        public void Update() { }
    }

    private sealed class FakeSensor : ISensor
    {
        public FakeSensor(string name, SensorType sensorType, float? value)
        {
            Name = name;
            SensorType = sensorType;
            Value = value;
        }

        public IControl? Control => null;
        public IHardware Hardware => null!;
        public Identifier Identifier => new("fake", SensorType.ToString().ToLowerInvariant(), Name);
        public int Index => 0;
        public bool IsDefaultHidden => false;
        public float? Max => Value;
        public float? Min => Value;
        public string Name { get; set; }
        public IReadOnlyList<IParameter> Parameters => Array.Empty<IParameter>();
        public SensorType SensorType { get; }
        public float? Value { get; }
        public IEnumerable<SensorValue> Values => Array.Empty<SensorValue>();
        public TimeSpan ValuesTimeWindow { get; set; }

        public void Accept(IVisitor visitor) => visitor.VisitSensor(this);
        public void ClearValues() { }
        public void ResetMax() { }
        public void ResetMin() { }
        public void Traverse(IVisitor visitor) { }
    }
}
