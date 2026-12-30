import Foundation

/// Consistent tabular telemetry formatting with graceful "—" fallback for unavailable sensors.
public enum TelemetryFormatter {
    public static let unavailable = "—"

    private static let posixLocale = Locale(identifier: "en_US_POSIX")

    /// Formats a 0..100 percentage value matching .NET invariant F{decimals} (IEEE toNearestOrEven) formatting.
    public static func percent(_ value: Double?, decimals: Int = 0) -> String {
        guard let v = value, v.isFinite else { return unavailable }
        let clamped = min(max(v, 0.0), 100.0)
        return "\(formatFixedToEven(clamped, decimals: decimals))%"
    }

    /// Formats a temperature reading in Celsius or Fahrenheit (matching .NET Math.Round banker's rounding).
    public static func temperature(_ tempC: Double?, unit: TemperatureUnit = .celsius) -> String {
        guard let v = tempC, v.isFinite else { return unavailable }
        if unit == .fahrenheit {
            let tempF = (v * 9.0 / 5.0) + 32.0
            let rounded = normalizeZero(tempF.rounded(.toNearestOrEven))
            return "\(Int64(rounded))°F"
        }
        let rounded = normalizeZero(v.rounded(.toNearestOrEven))
        return "\(Int64(rounded))°C"
    }

    /// Formats power draw in Watts.
    public static func watts(_ watts: Double?) -> String {
        guard let v = watts, v.isFinite else { return unavailable }
        return "\(formatFixedAwayFromZero(v, decimals: 1)) W"
    }

    /// Formats GPU power draw, rendering an explicit shared-APU label when integrated GPU power
    /// is rolled into the CPU/APU package rail rather than reported on an independent GPU sensor.
    public static func gpuPower(_ watts: Double?, isSharedPackagePower: Bool, compact: Bool = false) -> String {
        if let v = watts, v.isFinite {
            return self.watts(v)
        }
        if isSharedPackagePower {
            return compact ? "APU" : "Shared (APU)"
        }
        return unavailable
    }

    /// Formats a clock frequency supplied in MHz as GHz (>= 1000 MHz) or MHz.
    public static func frequencyMHz(_ mhz: Double?) -> String {
        guard let v = mhz, v.isFinite, v > 0 else { return unavailable }
        if v >= 1000.0 {
            return "\(formatFixedAwayFromZero(v / 1000.0, decimals: 2)) GHz"
        }
        return "\(formatFixedAwayFromZero(v, decimals: 0)) MHz"
    }

    /// Formats a byte count into B, KB, MB, or GB.
    public static func bytes(_ bytes: Int64?) -> String {
        guard let raw = bytes, raw >= 0 else { return unavailable }
        let value = Double(raw)
        let kb = 1024.0
        let mb = kb * 1024.0
        let gb = mb * 1024.0

        if value >= gb {
            return "\(formatFixedAwayFromZero(value / gb, decimals: 2)) GB"
        }
        if value >= mb {
            return "\(formatFixedAwayFromZero(value / mb, decimals: 1)) MB"
        }
        if value >= kb {
            return "\(formatFixedAwayFromZero(value / kb, decimals: 0)) KB"
        }
        return "\(formatFixedAwayFromZero(value, decimals: 0)) B"
    }

    /// Formats a memory size supplied in MB as GB or MB.
    public static func megabytes(_ mb: Double?) -> String {
        guard let v = mb, v.isFinite, v >= 0 else { return unavailable }
        if v >= 1024.0 {
            return "\(formatFixedAwayFromZero(v / 1024.0, decimals: 1)) GB"
        }
        return "\(formatFixedAwayFromZero(v, decimals: 0)) MB"
    }

    /// Formats storage throughput in bytes per second.
    public static func bytesPerSec(_ bytesPerSec: Double?) -> String {
        guard let value = bytesPerSec, value.isFinite, value >= 0 else { return unavailable }
        let kb = 1024.0
        let mb = kb * 1024.0
        let gb = mb * 1024.0

        if value >= gb {
            return "\(formatFixedAwayFromZero(value / gb, decimals: 2)) GB/s"
        }
        if value >= mb {
            return "\(formatFixedAwayFromZero(value / mb, decimals: 1)) MB/s"
        }
        if value >= kb {
            return "\(formatFixedAwayFromZero(value / kb, decimals: 0)) KB/s"
        }
        return "\(formatFixedAwayFromZero(value, decimals: 0)) B/s"
    }

    /// Formats network throughput in decimal bits/sec or binary bytes/sec.
    public static func networkRate(_ bytesPerSec: Double?, unit: NetworkUnit = .bitsPerSecond) -> String {
        guard let value = bytesPerSec, value.isFinite, value >= 0 else { return unavailable }
        if unit == .bytesPerSecond {
            return self.bytesPerSec(value)
        }
        let bitsPerSec = value * 8.0

        if bitsPerSec >= 1_000_000_000.0 {
            return "\(formatFixedAwayFromZero(bitsPerSec / 1_000_000_000.0, decimals: 2)) Gbps"
        }
        if bitsPerSec >= 1_000_000.0 {
            return "\(formatFixedAwayFromZero(bitsPerSec / 1_000_000.0, decimals: 1)) Mbps"
        }
        if bitsPerSec >= 1_000.0 {
            return "\(formatFixedAwayFromZero(bitsPerSec / 1_000.0, decimals: 0)) Kbps"
        }
        return "\(formatFixedAwayFromZero(bitsPerSec, decimals: 0)) bps"
    }

    /// Formats a fan speed in RPM with invariant thousands grouping (matching .NET Math.Round + N0).
    public static func rpm(_ rpm: Double?) -> String {
        guard let v = rpm, v.isFinite, v >= 0 else { return unavailable }
        let rounded = Int64(normalizeZero(v.rounded(.toNearestOrEven)))
        return "\(formatGroupedInt(rounded)) RPM"
    }

    /// Formats an elapsed uptime span cleanly.
    public static func uptime(_ uptimeSeconds: TimeInterval?) -> String {
        guard let secs = uptimeSeconds, secs.isFinite, secs >= 0 else { return unavailable }
        let totalSeconds = Int64(secs)
        let days = totalSeconds / 86_400
        let hours = (totalSeconds % 86_400) / 3_600
        let minutes = (totalSeconds % 3_600) / 60
        let seconds = totalSeconds % 60

        if days > 0 {
            return String(format: "%lldd %02lld:%02lld:%02lld", locale: posixLocale, days, hours, minutes, seconds)
        }
        return String(format: "%02lld:%02lld:%02lld", locale: posixLocale, hours, minutes, seconds)
    }

    /// Formats a floating-point number with IEEE banker's rounding (matching .NET standard F{n} format strings).
    public static func formatFixedToEven(_ value: Double, decimals: Int) -> String {
        let clampedDecimals = max(0, decimals)
        let factor = pow(10.0, Double(clampedDecimals))
        let scaled = (value * factor).rounded(.toNearestOrEven)
        let rounded = normalizeZero(scaled / factor)
        if clampedDecimals == 0 {
            return String(Int64(rounded))
        }
        return String(format: "%.\(clampedDecimals)f", locale: posixLocale, rounded)
    }

    /// Formats a floating-point number with AwayFromZero rounding (matching .NET custom 0/0.0/0.00 format strings).
    public static func formatFixedAwayFromZero(_ value: Double, decimals: Int) -> String {
        let clampedDecimals = max(0, decimals)
        let factor = pow(10.0, Double(clampedDecimals))
        let scaled = (value * factor).rounded(.toNearestOrAwayFromZero)
        let rounded = normalizeZero(scaled / factor)
        if clampedDecimals == 0 {
            return String(Int64(rounded))
        }
        return String(format: "%.\(clampedDecimals)f", locale: posixLocale, rounded)
    }

    private static func normalizeZero(_ value: Double) -> Double {
        value == 0.0 ? 0.0 : value
    }

    private static func formatGroupedInt(_ value: Int64) -> String {
        let negative = value < 0
        let digits = String(negative ? -value : value)
        var result = ""
        let count = digits.count
        for (idx, ch) in digits.enumerated() {
            if idx > 0 && (count - idx) % 3 == 0 {
                result.append(",")
            }
            result.append(ch)
        }
        return negative ? "-\(result)" : result
    }
}
