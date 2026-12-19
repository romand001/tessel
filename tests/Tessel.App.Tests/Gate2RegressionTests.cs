using System.Diagnostics;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Security.Principal;
using Tessel.App.Services;
using Tessel.Core;

namespace Tessel.App.Tests;

/// <summary>
/// Empirical Gate 2 regression tests for hardware telemetry edge cases observed on Windows 11.
/// </summary>
public sealed class Gate2RegressionTests
{
    [Fact]
    public async Task NativeWindowsTelemetryProvider_DetectsHardwareNpuWhenDxCoreNpuAndGpuEngineExist()
    {
        List<string> hardwareNpuLuids = QueryDxCoreHardwareNpuLuids();
        if (hardwareNpuLuids.Count == 0 || !PerformanceCounterCategory.Exists("GPU Engine"))
        {
            return;
        }

        var gpuEngine = new PerformanceCounterCategory("GPU Engine");
        string[] instances = gpuEngine.GetInstanceNames();
        bool hasLiveNpuEngineInstance = hardwareNpuLuids.Any(luid =>
            instances.Any(inst => inst.Contains(luid, StringComparison.OrdinalIgnoreCase)));

        if (!hasLiveNpuEngineInstance)
        {
            return;
        }

        using var provider = new NativeWindowsTelemetryProvider();
        NativeTelemetrySnapshot first = await provider.SampleAsync();
        await Task.Delay(150);
        NativeTelemetrySnapshot second = await provider.SampleAsync();

        Assert.True(
            second.Npu.IsAvailable,
            $"Host exposes DXCore HARDWARE_TYPE_NPU LUID(s) [{string.Join(", ", hardwareNpuLuids)}] with live GPU Engine PDH instances, but Npu.IsAvailable was false (Name='{first.Npu.Name}').");
    }

    [Fact]
    public void LibreHardwareMonitorProvider_DoesNotReportZeroedCpuTempOrPowerWhenNonElevated()
    {
        if (IsAdministrator())
        {
            return;
        }

        using var lhm = new LibreHardwareMonitorProvider();
        LibreHardwareSnapshot snapshot = lhm.Sample();

        Assert.True(
            snapshot.CpuPackageTempC is null or > 5.0,
            $"Non-elevated LibreHardwareMonitorProvider reported bogus CpuPackageTempC={snapshot.CpuPackageTempC} instead of null ('—').");

        Assert.True(
            snapshot.CpuPackagePowerWatts is null or > 0.0,
            $"Non-elevated LibreHardwareMonitorProvider reported bogus CpuPackagePowerWatts={snapshot.CpuPackagePowerWatts} instead of null ('—').");

        Assert.DoesNotContain(
            snapshot.Temperatures,
            t => t.Source.Equals("CPU", StringComparison.OrdinalIgnoreCase) && t.TemperatureC <= 0.0);
    }

    private static bool IsAdministrator()
    {
        using WindowsIdentity identity = WindowsIdentity.GetCurrent();
        return new WindowsPrincipal(identity).IsInRole(WindowsBuiltInRole.Administrator);
    }

    private static List<string> QueryDxCoreHardwareNpuLuids()
    {
        var luids = new List<string>();
        Guid iidFactory = new("78ee5945-c36e-4b13-a669-005dd11c0f06");
        Guid iidList = new("526c7776-40e9-459b-b711-f32ad76dfc28");
        Guid iidAdapter = new("f0db4c7f-fe5a-42a2-bd62-f2a6cf6fc83e");
        Guid attrNpu = new("d46140c4-add7-451b-9e56-06fe8c3b58ed");

        try
        {
            if (DXCoreCreateAdapterFactory(ref iidFactory, out IntPtr factoryPtr) < 0 || factoryPtr == IntPtr.Zero)
            {
                return luids;
            }

            var factory = (IDXCoreAdapterFactoryTest)Marshal.GetObjectForIUnknown(factoryPtr);
            try
            {
                Guid[] filter = [attrNpu];
                if (factory.CreateAdapterList(1, filter, ref iidList, out IntPtr listPtr) < 0 || listPtr == IntPtr.Zero)
                {
                    return luids;
                }

                var list = (IDXCoreAdapterListTest)Marshal.GetObjectForIUnknown(listPtr);
                try
                {
                    uint count = list.GetAdapterCount();
                    for (uint i = 0; i < count; i++)
                    {
                        if (list.GetAdapter(i, ref iidAdapter, out IntPtr adapterPtr) < 0 || adapterPtr == IntPtr.Zero)
                        {
                            continue;
                        }

                        var adapter = (IDXCoreAdapterTest)Marshal.GetObjectForIUnknown(adapterPtr);
                        try
                        {
                            if (!adapter.IsValid() || !adapter.IsPropertySupported(0))
                            {
                                continue;
                            }

                            IntPtr buf = Marshal.AllocHGlobal(8);
                            try
                            {
                                if (adapter.GetProperty(0, 8, buf) >= 0)
                                {
                                    uint low = (uint)Marshal.ReadInt32(buf, 0);
                                    int high = Marshal.ReadInt32(buf, 4);
                                    luids.Add(string.Create(CultureInfo.InvariantCulture, $"luid_0x{high:X8}_0x{low:X8}"));
                                }
                            }
                            finally
                            {
                                Marshal.FreeHGlobal(buf);
                            }
                        }
                        finally
                        {
                            Marshal.ReleaseComObject(adapter);
                            Marshal.Release(adapterPtr);
                        }
                    }
                }
                finally
                {
                    Marshal.ReleaseComObject(list);
                    Marshal.Release(listPtr);
                }
            }
            finally
            {
                Marshal.ReleaseComObject(factory);
                Marshal.Release(factoryPtr);
            }
        }
        catch
        {
            // Host without DXCore returns empty list
        }

        return luids;
    }

    [DllImport("dxcore.dll")]
    private static extern int DXCoreCreateAdapterFactory(ref Guid riid, out IntPtr ppvFactory);

    [ComImport, Guid("78ee5945-c36e-4b13-a669-005dd11c0f06"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IDXCoreAdapterFactoryTest
    {
        [PreserveSig]
        int CreateAdapterList(uint numAttributes, [MarshalAs(UnmanagedType.LPArray)] Guid[] filterAttributes, ref Guid riid, out IntPtr ppvAdapterList);
    }

    [ComImport, Guid("526c7776-40e9-459b-b711-f32ad76dfc28"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IDXCoreAdapterListTest
    {
        [PreserveSig]
        int GetAdapter(uint index, ref Guid riid, out IntPtr ppvAdapter);

        [PreserveSig]
        uint GetAdapterCount();

        [PreserveSig]
        [return: MarshalAs(UnmanagedType.U1)]
        bool IsStale();
    }

    [ComImport, Guid("f0db4c7f-fe5a-42a2-bd62-f2a6cf6fc83e"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IDXCoreAdapterTest
    {
        [PreserveSig]
        [return: MarshalAs(UnmanagedType.U1)]
        bool IsValid();

        [PreserveSig]
        [return: MarshalAs(UnmanagedType.U1)]
        bool IsAttributeSupported(ref Guid attributeGUID);

        [PreserveSig]
        [return: MarshalAs(UnmanagedType.U1)]
        bool IsPropertySupported(uint property);

        [PreserveSig]
        int GetProperty(uint property, nuint bufferSize, IntPtr propertyData);

        [PreserveSig]
        int GetPropertySize(uint property, out nuint bufferSize);
    }
}
