using Tessel.Core;
using Tessel.Linux.Telemetry;

namespace Tessel.Linux.Tests;

/// <summary>
/// Deterministic synthetic <c>/proc</c> and <c>/sys</c> fixture tests (running on both Linux and Windows)
/// plus a live unprivileged Linux host smoke test verifying <see cref="LinuxTelemetryProvider"/>
/// and <see cref="LinuxProcessTelemetryProvider"/>.
/// </summary>
public sealed class LinuxTelemetryTests
{
    [Fact]
    public void ProcParsers_CoverTopologyMeminfoThermalZoneBatteryAndSclk()
    {
        const string cpuInfo = """
            processor	: 0
            model name	: AMD Ryzen 9 9950X
            physical id	: 0
            core id		: 0

            processor	: 1
            model name	: AMD Ryzen 9 9950X
            physical id	: 0
            core id		: 1

            processor	: 2
            model name	: AMD Ryzen 9 9950X
            physical id	: 0
            core id		: 0

            processor	: 3
            model name	: AMD Ryzen 9 9950X
            physical id	: 0
            core id		: 1
            """;

        var (model, physGroups, logicalCount) = LinuxProcParsers.ParseCpuTopology(cpuInfo);
        Assert.Equal("AMD Ryzen 9 9950X", model);
        Assert.Equal(4, logicalCount);
        Assert.Equal(2, physGroups.Count);
        Assert.Equal([0, 2], physGroups[0]);
        Assert.Equal([1, 3], physGroups[1]);

        const string memInfo = """
            MemTotal:       33554432 kB
            MemFree:         8388608 kB
            MemAvailable:   16777216 kB
            Buffers:         1048576 kB
            Cached:          4194304 kB
            SReclaimable:    1048576 kB
            CommitLimit:    25165824 kB
            Committed_AS:   12582912 kB
            """;
        var mem = LinuxProcParsers.ParseMemInfo(memInfo);
        Assert.Equal(32.0, mem.TotalGB, precision: 3);
        Assert.Equal(16.0, mem.AvailableGB, precision: 3);
        Assert.Equal(16.0, mem.UsedGB, precision: 3);
        Assert.Equal(50.0, mem.UsedPercent, precision: 3);
        Assert.Equal(6.0, mem.CachedGB!.Value, precision: 3);
        Assert.Equal(12.0, mem.CommittedGB!.Value, precision: 3);

        Assert.Equal(3, LinuxProcParsers.ParseCoreTempIndex("Core 3"));
        Assert.Null(LinuxProcParsers.ParseCoreTempIndex("Package id 0"));

        const string sclk = "0: 500Mhz \n1: 2150Mhz *\n2: 2600Mhz \n";
        Assert.Equal(2150.0, LinuxProcParsers.ParsePpDpmSclkActiveMhz(sclk));

        Assert.Equal("CPU", LinuxProcParsers.ClassifyThermalZone("x86_pkg_temp"));
        Assert.Equal("CPU", LinuxProcParsers.ClassifyThermalZone("bcm2835_thermal"));
        Assert.Equal("System", LinuxProcParsers.ClassifyThermalZone("acpitz"));

        // 1.5 A * 12.0 V = 18.0 W
        Assert.Equal(18.0, LinuxProcParsers.ComputeBatteryWattsFromMicros(1_500_000, 12_000_000)!.Value, precision: 4);
        Assert.True(LinuxProcParsers.IsPhysicalBlockDevice("nvme0n1"));
        Assert.False(LinuxProcParsers.IsPhysicalBlockDevice("loop0"));
        Assert.False(LinuxProcParsers.IsPhysicalBlockDevice("dm-0"));
        Assert.True(LinuxProcParsers.IsIgnoredNetworkInterface("docker0"));
        Assert.False(LinuxProcParsers.IsIgnoredNetworkInterface("enp5s0"));
    }

    [Fact]
    public void SyntheticProcAndSysTree_SamplesCpuRaplWraparoundHwmonDrmApuNpuDiskNetAndBattery()
    {
        string tempRoot = Path.Combine(Path.GetTempPath(), $"tessel-linux-synth-{Guid.NewGuid():N}");
        string proc = Path.Combine(tempRoot, "proc");
        string sys = Path.Combine(tempRoot, "sys");

        try
        {
            WriteFile(proc, "uptime", "3600.5 7200.0\n");
            WriteFile(proc, "cpuinfo", """
                processor	: 0
                model name	: AMD Ryzen AI 9 HX 370
                physical id	: 0
                core id		: 0

                processor	: 1
                model name	: AMD Ryzen AI 9 HX 370
                physical id	: 0
                core id		: 0
                """);
            WriteFile(proc, "meminfo", "MemTotal: 16777216 kB\nMemAvailable: 8388608 kB\nCached: 2097152 kB\n");
            WriteFile(proc, "stat", "cpu  100 0 100 800 0 0 0 0\ncpu0 50 0 50 400 0 0 0 0\ncpu1 50 0 50 400 0 0 0 0\n");
            WriteFile(proc, "diskstats", "259 0 nvme0n1 10 0 1000 0 5 0 2000 0 0 100 0\n7 0 loop0 1 0 10 0 0 0 0 0 0 0 0\n");
            WriteFile(proc, Path.Combine("net", "dev"), """
                Inter-|   Receive | Transmit
                 face |bytes    packets errs drop fifo frame compressed multicast|bytes    packets errs drop fifo colls carrier compressed
                    lo: 1000 10 0 0 0 0 0 0 1000 10 0 0 0 0 0 0
                enp5s0: 1000000 100 0 0 0 0 0 0 500000 50 0 0 0 0 0 0
                """);

            // cpufreq
            WriteFile(sys, Path.Combine("devices", "system", "cpu", "cpu0", "cpufreq", "scaling_cur_freq"), "4200000\n");
            WriteFile(sys, Path.Combine("devices", "system", "cpu", "cpu1", "cpufreq", "scaling_cur_freq"), "3800000\n");

            // block devices & network sysfs
            Directory.CreateDirectory(Path.Combine(sys, "block", "nvme0n1"));
            Directory.CreateDirectory(Path.Combine(sys, "block", "loop0"));
            WriteFile(sys, Path.Combine("class", "net", "enp5s0", "operstate"), "up\n");
            WriteFile(sys, Path.Combine("class", "net", "enp5s0", "speed"), "2500\n");

            // hwmon: CPU coretemp + fan + NVMe
            WriteFile(sys, Path.Combine("class", "hwmon", "hwmon0", "name"), "coretemp\n");
            WriteFile(sys, Path.Combine("class", "hwmon", "hwmon0", "temp1_input"), "62000\n");
            WriteFile(sys, Path.Combine("class", "hwmon", "hwmon0", "temp1_label"), "Package id 0\n");
            WriteFile(sys, Path.Combine("class", "hwmon", "hwmon0", "temp2_input"), "60000\n");
            WriteFile(sys, Path.Combine("class", "hwmon", "hwmon0", "temp2_label"), "Core 0\n");
            WriteFile(sys, Path.Combine("class", "hwmon", "hwmon0", "fan1_input"), "1450\n");
            WriteFile(sys, Path.Combine("class", "hwmon", "hwmon0", "fan1_label"), "CPU Fan\n");

            WriteFile(sys, Path.Combine("class", "hwmon", "hwmon1", "name"), "nvme\n");
            WriteFile(sys, Path.Combine("class", "hwmon", "hwmon1", "temp1_input"), "43000\n");
            WriteFile(sys, Path.Combine("class", "hwmon", "hwmon1", "temp1_label"), "nvme0n1 Composite\n");

            // RAPL wraparound test: Linux sysfs uses ':' in directory names ('intel-rapl:0'), which NTFS forbids on Windows.
            // Fall back to hwmon CPU power on Windows so both CPU wattage and APU shared-package-power assertions still run.
            bool canTestRaplColonDir = !OperatingSystem.IsWindows();
            if (canTestRaplColonDir)
            {
                WriteFile(sys, Path.Combine("class", "powercap", "intel-rapl:0", "max_energy_range_uj"), "100000000\n");
                WriteFile(sys, Path.Combine("class", "powercap", "intel-rapl:0", "energy_uj"), "90000000\n");
            }
            else
            {
                WriteFile(sys, Path.Combine("class", "hwmon", "hwmon0", "power1_average"), "35000000\n");
            }

            // AMD integrated APU DRM (no GPU power sensor -> IsSharedPackagePower = true)
            WriteFile(sys, Path.Combine("class", "drm", "card0", "device", "vendor"), "0x1002\n");
            WriteFile(sys, Path.Combine("class", "drm", "card0", "device", "gpu_busy_percent"), "45\n");
            WriteFile(sys, Path.Combine("class", "drm", "card0", "device", "mem_info_vram_total"), (512L * 1024 * 1024).ToString());
            WriteFile(sys, Path.Combine("class", "drm", "card0", "device", "mem_info_vram_used"), (256L * 1024 * 1024).ToString());
            WriteFile(sys, Path.Combine("class", "drm", "card0", "device", "pp_dpm_sclk"), "0: 800Mhz\n1: 2200Mhz *\n");
            WriteFile(sys, Path.Combine("class", "drm", "card0", "device", "hwmon", "hwmon2", "temp1_input"), "54000\n");
            WriteFile(sys, Path.Combine("class", "drm", "card0", "device", "hwmon", "hwmon2", "temp1_label"), "edge\n");
            WriteFile(sys, Path.Combine("class", "drm", "card0", "device", "hwmon", "hwmon2", "temp2_input"), "63000\n");
            WriteFile(sys, Path.Combine("class", "drm", "card0", "device", "hwmon", "hwmon2", "temp2_label"), "junction\n");

            // Linux AMD XDNA NPU
            WriteFile(sys, Path.Combine("class", "accel", "accel0", "device", "uevent"), "DRIVER=amdxdna\n");
            WriteFile(sys, Path.Combine("class", "accel", "accel0", "device", "busy_percent"), "37\n");

            // Battery via current_now & voltage_now fallback
            WriteFile(sys, Path.Combine("class", "power_supply", "BAT0", "type"), "Battery\n");
            WriteFile(sys, Path.Combine("class", "power_supply", "BAT0", "capacity"), "82\n");
            WriteFile(sys, Path.Combine("class", "power_supply", "BAT0", "status"), "Discharging\n");
            WriteFile(sys, Path.Combine("class", "power_supply", "BAT0", "current_now"), "1500000\n");
            WriteFile(sys, Path.Combine("class", "power_supply", "BAT0", "voltage_now"), "12000000\n");

            using var provider = new LinuxTelemetryProvider(proc, sys);
            SystemTelemetrySnapshot tick1 = provider.SampleSync(overrideDeltaSeconds: 1.0);
            Assert.Equal("AMD Ryzen AI 9 HX 370", tick1.Cpu.Name);
            Assert.Equal(1, tick1.Cpu.PhysicalCoreCount);
            Assert.Equal(2, tick1.Cpu.LogicalThreadCount);
            Assert.Equal(4000.0, tick1.Cpu.ClockMHz!.Value, precision: 2);
            Assert.Equal(62.0, tick1.Cpu.PackageTempC!.Value, precision: 2);
            Assert.Equal(60.0, tick1.Cpu.PhysicalCores[0].TemperatureC!.Value, precision: 2);
            Assert.True(tick1.Npu.IsAvailable);
            Assert.Equal("AMD XDNA NPU", tick1.Npu.Name);
            Assert.Equal(37.0, tick1.Npu.UtilizationPercent!.Value, precision: 2);

            // Advance counters for tick 2 (1.0 second elapsed) including RAPL wraparound: (100M - 90M) + 25M = 35M uJ => 35 W
            WriteFile(proc, "stat", "cpu  150 0 150 900 0 0 0 0\ncpu0 90 0 70 440 0 0 0 0\ncpu1 60 0 80 460 0 0 0 0\n");
            WriteFile(proc, "diskstats", "259 0 nvme0n1 20 0 3048 0 10 0 3024 0 0 350 0\n");
            WriteFile(proc, Path.Combine("net", "dev"), """
                Inter-|   Receive | Transmit
                 face |bytes    packets errs drop fifo frame compressed multicast|bytes    packets errs drop fifo colls carrier compressed
                    lo: 2000 20 0 0 0 0 0 0 2000 20 0 0 0 0 0 0
                enp5s0: 2048576 200 0 0 0 0 0 0 1024288 100 0 0 0 0 0 0
                """);
            if (canTestRaplColonDir)
            {
                WriteFile(sys, Path.Combine("class", "powercap", "intel-rapl:0", "energy_uj"), "25000000\n");
            }

            SystemTelemetrySnapshot tick2 = provider.SampleSync(overrideDeltaSeconds: 1.0);
            Assert.Equal(50.0, tick2.Cpu.TotalLoadPercent, precision: 2);
            Assert.Equal(35.0, tick2.Cpu.PowerWatts!.Value, precision: 2);
            Assert.Equal("AMD Radeon GPU", tick2.Gpu.Name);
            Assert.True(tick2.Gpu.IsSharedPackagePower);
            Assert.Equal(2200.0, tick2.Gpu.CoreClockMHz!.Value, precision: 2);
            Assert.Equal(54.0, tick2.Gpu.TemperatureC!.Value, precision: 2);
            Assert.Equal(63.0, tick2.Gpu.HotspotTempC!.Value, precision: 2);
            Assert.Equal(1048576.0, tick2.Storage.TotalReadBytesPerSec, precision: 1);
            Assert.Equal(524288.0, tick2.Storage.TotalWriteBytesPerSec, precision: 1);
            Assert.Equal(25.0, tick2.Storage.MaxActivePercent!.Value, precision: 2);
            Assert.Equal("enp5s0", tick2.Network.AdapterName);
            Assert.Equal("2.5 Gbps", tick2.Network.LinkSpeedText);
            Assert.Equal(1048576.0, tick2.Network.DownloadBytesPerSec, precision: 1);
            Assert.Equal(524288.0, tick2.Network.UploadBytesPerSec, precision: 1);
            Assert.Single(tick2.PowerCooling.Fans);
            Assert.Equal(1450.0, tick2.PowerCooling.Fans[0].Rpm, precision: 1);
            Assert.True(tick2.PowerCooling.Battery.IsPresent);
            Assert.Equal(18.0, tick2.PowerCooling.Battery.PowerWatts!.Value, precision: 2);
        }
        finally
        {
            if (Directory.Exists(tempRoot)) Directory.Delete(tempRoot, recursive: true);
        }
    }

    [Fact]
    public void SyntheticProcProcesses_ComputesDeltasNvmlGpuAndDetectsPidReuse()
    {
        string proc = Path.Combine(Path.GetTempPath(), $"tessel-linux-proc-{Guid.NewGuid():N}");
        try
        {
            WriteFile(proc, "uptime", "500.0 1000.0\n");
            // 22 fields after ')': state ppid pgrp session tty tpgid flags minflt cminflt majflt cmajflt utime stime cutime cstime priority nice threads itrealvalue starttime vsize rss
            WriteFile(proc, Path.Combine("420", "stat"), "420 (my app (v1)) S 1 420 420 0 -1 0 0 0 0 0 100 50 0 0 20 0 8 0 1000 0 2500\n");
            WriteFile(proc, Path.Combine("420", "status"), "Name:\tmy app (v1)\nRssAnon:\t4096 kB\n");
            WriteFile(proc, Path.Combine("420", "io"), "read_bytes: 1000\nwrite_bytes: 500\n");
            Directory.CreateDirectory(Path.Combine(proc, "420", "fd"));
            WriteFile(proc, Path.Combine("420", "fd", "0"), "");
            WriteFile(proc, Path.Combine("420", "fd", "1"), "");

            var nvml = new FakeNvmlProvider(
                new NvmlGpuSnapshot("NVIDIA RTX 4090", 50, 2500, 62, 220, 8192, 24576),
                new Dictionary<int, double> { [420] = 33.0 });

            using var procProvider = new LinuxProcessTelemetryProvider(
                proc,
                nvml,
                overrideClkTck: 100.0,
                overridePageSize: 4096,
                overrideCpuCount: 4);

            IReadOnlyList<ProcessMetricsSnapshot> first = procProvider.SampleProcessesSync(overrideDeltaSeconds: 1.0);
            ProcessMetricsSnapshot p1 = Assert.Single(first);
            Assert.Equal("my app (v1)", p1.Name);
            Assert.Equal(420, p1.Pid);
            Assert.Equal(1, p1.ParentPid);
            Assert.Equal(2500 * 4096L, p1.WorkingSetBytes);
            Assert.Equal(4096 * 1024L, p1.PrivateBytes);
            Assert.Equal(8, p1.ThreadCount);
            Assert.Equal(2, p1.HandleCount);
            Assert.Equal(33.0, p1.GpuPercent);

            // Second tick: +200 CPU ticks over 1s across 4 CPUs = 50% CPU; +4096 IO bytes = 4096 B/s
            WriteFile(proc, Path.Combine("420", "stat"), "420 (my app (v1)) S 1 420 420 0 -1 0 0 0 0 0 250 100 0 0 20 0 8 0 1000 0 2500\n");
            WriteFile(proc, Path.Combine("420", "io"), "read_bytes: 3096\nwrite_bytes: 2500\n");

            ProcessMetricsSnapshot? p2 = procProvider.SampleSingleProcessSync(420, p1, overrideDeltaSeconds: 1.0);
            Assert.NotNull(p2);
            Assert.False(p2!.IsExited);
            Assert.Equal(50.0, p2.CpuPercent, precision: 2);
            Assert.Equal(4096.0, p2.DiskBytesPerSec, precision: 1);

            // Simulate PID reuse with a much later start_time_ticks (1000 -> 5000 = +40s)
            WriteFile(proc, Path.Combine("420", "stat"), "420 (different) S 1 420 420 0 -1 0 0 0 0 0 10 0 0 0 20 0 1 0 5000 0 100\n");
            ProcessMetricsSnapshot? reused = procProvider.SampleSingleProcessSync(420, p2, overrideDeltaSeconds: 1.0);
            Assert.NotNull(reused);
            Assert.True(reused!.IsExited);
            Assert.Equal("my app (v1)", reused.Name);
        }
        finally
        {
            if (Directory.Exists(proc)) Directory.Delete(proc, recursive: true);
        }
    }

    [Fact]
    public async Task LiveHostLinuxTelemetryAndProcesses_SmokeUnprivileged()
    {
        if (!OperatingSystem.IsLinux())
        {
            return;
        }

        using var telemetry = new LinuxTelemetryProvider();
        using var processes = new LinuxProcessTelemetryProvider(telemetry.SharedNvml);

        SystemTelemetrySnapshot first = await telemetry.SampleAsync();
        await Task.Delay(60);
        SystemTelemetrySnapshot second = await telemetry.SampleAsync();

        Assert.False(string.IsNullOrWhiteSpace(second.Cpu.Name));
        Assert.True(second.Cpu.PhysicalCoreCount >= 1);
        Assert.True(second.Cpu.LogicalThreadCount >= second.Cpu.PhysicalCoreCount);
        Assert.True(second.Memory.TotalGB > 0.0);
        Assert.InRange(second.Cpu.TotalLoadPercent, 0.0, 100.0);
        Assert.True(first.ProcessCount > 0);

        IReadOnlyList<ProcessMetricsSnapshot> procList = await processes.SampleProcessesAsync();
        Assert.NotEmpty(procList);
        Assert.Contains(procList, p => p.Pid == Environment.ProcessId);

        ProcessMetricsSnapshot? self = await processes.SampleSingleProcessAsync(Environment.ProcessId, null);
        Assert.NotNull(self);
        Assert.False(self!.IsExited);
    }

    private static void WriteFile(string root, string relativePath, string content)
    {
        string full = Path.Combine(root, relativePath);
        string? dir = Path.GetDirectoryName(full);
        if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
        File.WriteAllText(full, content);
    }
}
