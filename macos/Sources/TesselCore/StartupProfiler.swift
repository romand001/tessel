import Dispatch
import Foundation

/// Immutable millisecond timing breakdown captured during macOS application startup.
public struct StartupTimingReport: Equatable, Sendable {
    public let appInitMs: Double?
    public let windowCreatedMs: Double?
    public let windowShownMs: Double?
    public let timeToFirstFrameMs: Double?
    public let timeToFirstTelemetryMs: Double?

    public init(
        appInitMs: Double?,
        windowCreatedMs: Double?,
        windowShownMs: Double?,
        timeToFirstFrameMs: Double?,
        timeToFirstTelemetryMs: Double?
    ) {
        self.appInitMs = appInitMs
        self.windowCreatedMs = windowCreatedMs
        self.windowShownMs = windowShownMs
        self.timeToFirstFrameMs = timeToFirstFrameMs
        self.timeToFirstTelemetryMs = timeToFirstTelemetryMs
    }

    public func toJson() -> String {
        func fmt(_ value: Double?) -> String {
            guard let value, value.isFinite else { return "null" }
            return String(format: "%.2f", locale: Locale(identifier: "en_US_POSIX"), value)
        }
        return "{\"appInitMs\":\(fmt(appInitMs)),\"windowCreatedMs\":\(fmt(windowCreatedMs)),\"windowShownMs\":\(fmt(windowShownMs)),\"timeToFirstFrameMs\":\(fmt(timeToFirstFrameMs)),\"timeToFirstTelemetryMs\":\(fmt(timeToFirstTelemetryMs))}"
    }
}

/// Lightweight monotonic startup profiler mirroring C# `StartupProfiler` for cross-platform benchmarks.
public enum StartupProfiler {
    private enum Milestone {
        case appInitialized
        case windowCreated
        case windowShown
        case firstFrameRendered
        case firstTelemetryApplied
    }

    private final class StateBox: @unchecked Sendable {
        let lock = NSLock()
        var processMainNs: UInt64 = 0
        var appInitNs: UInt64 = 0
        var windowCreatedNs: UInt64 = 0
        var windowShownNs: UInt64 = 0
        var firstFrameNs: UInt64 = 0
        var firstTelemetryNs: UInt64 = 0
    }

    private static let state = StateBox()

    public static func markProcessMain(uptimeNanoseconds: UInt64? = nil) {
        let now = uptimeNanoseconds ?? DispatchTime.now().uptimeNanoseconds
        state.lock.lock()
        state.processMainNs = now
        state.appInitNs = 0
        state.windowCreatedNs = 0
        state.windowShownNs = 0
        state.firstFrameNs = 0
        state.firstTelemetryNs = 0
        state.lock.unlock()
    }

    public static func markAppInitialized() { recordOnce(.appInitialized) }
    public static func markWindowCreated() { recordOnce(.windowCreated) }
    public static func markWindowShown() { recordOnce(.windowShown) }
    public static func markFirstFrameRendered() { recordOnce(.firstFrameRendered) }
    public static func markFirstTelemetryApplied() { recordOnce(.firstTelemetryApplied) }

    public static func snapshot() -> StartupTimingReport {
        state.lock.lock()
        let start = state.processMainNs
        let appInit = state.appInitNs
        let winCreated = state.windowCreatedNs
        let winShown = state.windowShownNs
        let firstFrame = state.firstFrameNs
        let firstTel = state.firstTelemetryNs
        state.lock.unlock()

        guard start > 0 else {
            return StartupTimingReport(
                appInitMs: nil,
                windowCreatedMs: nil,
                windowShownMs: nil,
                timeToFirstFrameMs: nil,
                timeToFirstTelemetryMs: nil
            )
        }

        func elapsedMs(_ end: UInt64) -> Double? {
            guard end >= start && end > 0 else { return nil }
            return Double(end - start) / 1_000_000.0
        }

        return StartupTimingReport(
            appInitMs: elapsedMs(appInit),
            windowCreatedMs: elapsedMs(winCreated),
            windowShownMs: elapsedMs(winShown),
            timeToFirstFrameMs: elapsedMs(firstFrame),
            timeToFirstTelemetryMs: elapsedMs(firstTel)
        )
    }

    public static func parseBenchmarkArgument(_ args: [String]) -> (enabled: Bool, waitForTelemetry: Bool) {
        var found = false
        var waitTelemetry = false
        for raw in args {
            let arg = raw.trimmingCharacters(in: .whitespacesAndNewlines)
            if arg.caseInsensitiveCompare("--benchmark-startup") == .orderedSame {
                found = true
            } else if arg.lowercased().hasPrefix("--benchmark-startup=") {
                found = true
                let val = String(arg.dropFirst("--benchmark-startup=".count)).lowercased()
                if val == "telemetry" || val == "full" {
                    waitTelemetry = true
                }
            } else if arg.caseInsensitiveCompare("--wait-telemetry") == .orderedSame {
                waitTelemetry = true
            }
        }
        return (found, waitTelemetry)
    }

    private static func recordOnce(_ milestone: Milestone) {
        let now = DispatchTime.now().uptimeNanoseconds
        state.lock.lock()
        defer { state.lock.unlock() }
        if state.processMainNs == 0 {
            state.processMainNs = now
        }
        switch milestone {
        case .appInitialized:
            if state.appInitNs == 0 { state.appInitNs = now }
        case .windowCreated:
            if state.windowCreatedNs == 0 { state.windowCreatedNs = now }
        case .windowShown:
            if state.windowShownNs == 0 { state.windowShownNs = now }
        case .firstFrameRendered:
            if state.firstFrameNs == 0 { state.firstFrameNs = now }
        case .firstTelemetryApplied:
            if state.firstTelemetryNs == 0 { state.firstTelemetryNs = now }
        }
    }
}
