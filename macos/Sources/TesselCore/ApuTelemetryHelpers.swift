import Foundation

/// Classifies whether a GPU adapter name corresponds to an integrated APU/iGPU/Apple Silicon GPU
/// whose power draw may be rolled into the shared CPU/SoC package power rail.
public enum IntegratedGpuClassifier {
    private static let discreteRegex = try! NSRegularExpression(
        pattern: #"\b(?:RTX|GTX|GeForce|Quadro|Tesla|Titan|FirePro|RX(?:\s*\d+\w*)?|Radeon(?:\(TM\))?\s+Pro\s+W\d+\w*|Arc(?:\(TM\))?\s+[AB]\d+\w*)\b"#,
        options: [.caseInsensitive]
    )

    private static let amdIntegratedRegex = try! NSRegularExpression(
        pattern: #"\bRadeon(?:\(TM\))?\s+(?:[6789]\d0M|Graphics|Vega)\b"#,
        options: [.caseInsensitive]
    )

    private static let intelIntegratedRegex = try! NSRegularExpression(
        pattern: #"\bIntel(?:\(R\))?\s+(?:UHD|HD\s+Graphics|Iris|Arc(?:\(TM\))?\s+Graphics|Graphics)\b"#,
        options: [.caseInsensitive]
    )

    private static let appleIntegratedRegex = try! NSRegularExpression(
        pattern: #"\bApple\s+(?:M\d+\w*|GPU)\b"#,
        options: [.caseInsensitive]
    )

    /// Returns true when gpuName matches a known integrated APU/iGPU/Apple Silicon pattern
    /// and does not match any discrete graphics card signature.
    public static func isLikelyIntegratedGpu(_ gpuName: String?) -> Bool {
        guard let raw = gpuName, !raw.trimmingCharacters(in: .whitespacesAndNewlines).isEmpty else {
            return false
        }

        let range = NSRange(raw.startIndex..<raw.endIndex, in: raw)
        if discreteRegex.firstMatch(in: raw, options: [], range: range) != nil {
            return false
        }

        return amdIntegratedRegex.firstMatch(in: raw, options: [], range: range) != nil
            || intelIntegratedRegex.firstMatch(in: raw, options: [], range: range) != nil
            || appleIntegratedRegex.firstMatch(in: raw, options: [], range: range) != nil
    }
}

/// Builds adaptive hover tooltips for individual CPU core/thread cells so unavailable per-core
/// temperatures are omitted instead of showing dead placeholders while exposed power is shown.
public enum CoreTooltipFormatter {
    /// Formats a core/thread hover tooltip containing label, load, clock, and optional temperature/power.
    public static func format(_ sample: CoreSample, temperatureUnit: TemperatureUnit = .celsius) -> String {
        var parts: [String] = [
            sample.label,
            "Load: \(TelemetryFormatter.percent(sample.loadPercent))",
            "Clock: \(TelemetryFormatter.frequencyMHz(sample.clockMHz))"
        ]

        if let temp = sample.temperatureC, temp.isFinite {
            parts.append("Temp: \(TelemetryFormatter.temperature(temp, unit: temperatureUnit))")
        }

        if let power = sample.powerWatts, power.isFinite, power > 0.0 {
            parts.append("Power: \(TelemetryFormatter.watts(power))")
        }

        return parts.joined(separator: "  •  ")
    }
}
