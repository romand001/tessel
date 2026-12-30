using System.Globalization;

namespace Tessel.Core;

/// <summary>
/// Consistent tabular telemetry formatting with graceful "—" fallback for unavailable sensors.
/// </summary>
public static class TelemetryFormatter
{
    public const string Unavailable = "—";

    /// <summary>
    /// Formats a 0..100 percentage value.
    /// </summary>
    public static string Percent(double? value, int decimals = 0)
    {
        if (!IsValid(value))
        {
            return Unavailable;
        }

        double clamped = Math.Clamp(value!.Value, 0.0, 100.0);
        return string.Create(CultureInfo.InvariantCulture, $"{clamped.ToString($"F{decimals}", CultureInfo.InvariantCulture)}%");
    }

    /// <summary>
    /// Formats a temperature reading in Celsius.
    /// </summary>
    public static string Temperature(double? tempC) => Temperature(tempC, TemperatureUnit.Celsius);

    /// <summary>
    /// Formats a temperature reading in either Celsius or Fahrenheit.
    /// </summary>
    public static string Temperature(double? tempC, TemperatureUnit unit)
    {
        if (!IsValid(tempC))
        {
            return Unavailable;
        }

        if (unit == TemperatureUnit.Fahrenheit)
        {
            double tempF = (tempC!.Value * 9.0 / 5.0) + 32.0;
            return string.Create(CultureInfo.InvariantCulture, $"{Math.Round(tempF):0}°F");
        }

        return string.Create(CultureInfo.InvariantCulture, $"{Math.Round(tempC!.Value):0}°C");
    }

    /// <summary>
    /// Formats power draw in Watts.
    /// </summary>
    public static string Watts(double? watts)
    {
        if (!IsValid(watts))
        {
            return Unavailable;
        }

        return string.Create(CultureInfo.InvariantCulture, $"{watts!.Value:0.0} W");
    }

    /// <summary>
    /// Formats GPU power draw, rendering an explicit shared-APU label when integrated GPU power
    /// is rolled into the CPU/APU package rail rather than reported on an independent GPU sensor.
    /// </summary>
    public static string GpuPower(double? watts, bool isSharedPackagePower, bool compact = false)
    {
        if (IsValid(watts))
        {
            return Watts(watts);
        }

        if (isSharedPackagePower)
        {
            return compact ? "APU" : "Shared (APU)";
        }

        return Unavailable;
    }

    /// <summary>
    /// Formats a clock frequency supplied in MHz as GHz (>= 1000 MHz) or MHz.
    /// </summary>
    public static string FrequencyMHz(double? mhz)
    {
        if (!IsValid(mhz) || mhz!.Value <= 0)
        {
            return Unavailable;
        }

        if (mhz.Value >= 1000.0)
        {
            return string.Create(CultureInfo.InvariantCulture, $"{mhz.Value / 1000.0:0.00} GHz");
        }

        return string.Create(CultureInfo.InvariantCulture, $"{mhz.Value:0} MHz");
    }

    /// <summary>
    /// Formats a byte count into KB, MB, or GB.
    /// </summary>
    public static string Bytes(long? bytes)
    {
        if (bytes is null || bytes.Value < 0)
        {
            return Unavailable;
        }

        double value = bytes.Value;
        const double kb = 1024.0;
        const double mb = kb * 1024.0;
        const double gb = mb * 1024.0;

        if (value >= gb)
        {
            return string.Create(CultureInfo.InvariantCulture, $"{value / gb:0.00} GB");
        }

        if (value >= mb)
        {
            return string.Create(CultureInfo.InvariantCulture, $"{value / mb:0.0} MB");
        }

        if (value >= kb)
        {
            return string.Create(CultureInfo.InvariantCulture, $"{value / kb:0} KB");
        }

        return string.Create(CultureInfo.InvariantCulture, $"{value:0} B");
    }

    /// <summary>
    /// Formats a memory size supplied in MB as GB or MB.
    /// </summary>
    public static string Megabytes(double? mb)
    {
        if (!IsValid(mb) || mb!.Value < 0)
        {
            return Unavailable;
        }

        if (mb.Value >= 1024.0)
        {
            return string.Create(CultureInfo.InvariantCulture, $"{mb.Value / 1024.0:0.0} GB");
        }

        return string.Create(CultureInfo.InvariantCulture, $"{mb.Value:0} MB");
    }

    /// <summary>
    /// Formats storage throughput in bytes per second.
    /// </summary>
    public static string BytesPerSec(double? bytesPerSec)
    {
        if (!IsValid(bytesPerSec) || bytesPerSec!.Value < 0)
        {
            return Unavailable;
        }

        double value = bytesPerSec.Value;
        const double kb = 1024.0;
        const double mb = kb * 1024.0;
        const double gb = mb * 1024.0;

        if (value >= gb)
        {
            return string.Create(CultureInfo.InvariantCulture, $"{value / gb:0.00} GB/s");
        }

        if (value >= mb)
        {
            return string.Create(CultureInfo.InvariantCulture, $"{value / mb:0.0} MB/s");
        }

        if (value >= kb)
        {
            return string.Create(CultureInfo.InvariantCulture, $"{value / kb:0} KB/s");
        }

        return string.Create(CultureInfo.InvariantCulture, $"{value:0} B/s");
    }

    /// <summary>
    /// Formats network throughput from bytes/sec into bps / Kbps / Mbps / Gbps.
    /// </summary>
    public static string NetworkRate(double? bytesPerSec) => NetworkRate(bytesPerSec, NetworkUnit.BitsPerSecond);

    /// <summary>
    /// Formats network throughput in either decimal bits/sec or binary bytes/sec.
    /// </summary>
    public static string NetworkRate(double? bytesPerSec, NetworkUnit unit)
    {
        if (!IsValid(bytesPerSec) || bytesPerSec!.Value < 0)
        {
            return Unavailable;
        }

        if (unit == NetworkUnit.BytesPerSecond)
        {
            return BytesPerSec(bytesPerSec);
        }

        double bitsPerSec = bytesPerSec.Value * 8.0;

        if (bitsPerSec >= 1_000_000_000.0)
        {
            return string.Create(CultureInfo.InvariantCulture, $"{bitsPerSec / 1_000_000_000.0:0.00} Gbps");
        }

        if (bitsPerSec >= 1_000_000.0)
        {
            return string.Create(CultureInfo.InvariantCulture, $"{bitsPerSec / 1_000_000.0:0.0} Mbps");
        }

        if (bitsPerSec >= 1_000.0)
        {
            return string.Create(CultureInfo.InvariantCulture, $"{bitsPerSec / 1_000.0:0} Kbps");
        }

        return string.Create(CultureInfo.InvariantCulture, $"{bitsPerSec:0} bps");
    }

    /// <summary>
    /// Formats a fan speed in RPM.
    /// </summary>
    public static string Rpm(double? rpm)
    {
        if (!IsValid(rpm) || rpm!.Value < 0)
        {
            return Unavailable;
        }

        return string.Create(CultureInfo.InvariantCulture, $"{Math.Round(rpm.Value):N0} RPM");
    }

    /// <summary>
    /// Formats an elapsed uptime span cleanly.
    /// </summary>
    public static string Uptime(TimeSpan? uptime)
    {
        if (uptime is null || uptime.Value < TimeSpan.Zero)
        {
            return Unavailable;
        }

        TimeSpan u = uptime.Value;
        if (u.Days > 0)
        {
            return string.Create(CultureInfo.InvariantCulture, $"{u.Days}d {u.Hours:00}:{u.Minutes:00}:{u.Seconds:00}");
        }

        return string.Create(CultureInfo.InvariantCulture, $"{u.Hours:00}:{u.Minutes:00}:{u.Seconds:00}");
    }

    private static bool IsValid(double? value)
    {
        return value is not null && !double.IsNaN(value.Value) && !double.IsInfinity(value.Value);
    }
}
