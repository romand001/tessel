import AppKit
import Foundation
import TesselCore

/// Persists and loads `AppSettings` atomically as JSON under
/// `~/Library/Application Support/Tessel/settings.json` (or custom URLs for deterministic testing).
public final class SettingsStore: SettingsStoring {
    private let lock = NSLock()
    public let fileURL: URL
    private let virtualScreenBoundsProvider: () -> WindowBounds

    public init(
        fileURL: URL? = nil,
        virtualScreenBoundsProvider: (() -> WindowBounds)? = nil
    ) {
        self.fileURL = fileURL ?? Self.defaultSettingsURL()
        self.virtualScreenBoundsProvider = virtualScreenBoundsProvider ?? Self.currentVirtualScreenBounds
    }

    public static func defaultSettingsURL() -> URL {
        let fm = FileManager.default
        if let appSupport = fm.urls(for: .applicationSupportDirectory, in: .userDomainMask).first {
            return appSupport
                .appendingPathComponent("Tessel", isDirectory: true)
                .appendingPathComponent("settings.json")
        }
        return fm.homeDirectoryForCurrentUser
            .appendingPathComponent("Library", isDirectory: true)
            .appendingPathComponent("Application Support", isDirectory: true)
            .appendingPathComponent("Tessel", isDirectory: true)
            .appendingPathComponent("settings.json")
    }

    /// Loads persisted settings or returns normalized defaults if missing or corrupt.
    public func load() -> AppSettings {
        lock.lock()
        defer { lock.unlock() }

        guard FileManager.default.fileExists(atPath: fileURL.path) else {
            return AppSettings()
        }

        do {
            let data = try Data(contentsOf: fileURL)
            guard !data.isEmpty else { return AppSettings() }
            let decoded = try JSONDecoder().decode(AppSettings.self, from: data)
            return normalizeAndClamp(decoded)
        } catch {
            return AppSettings()
        }
    }

    /// Atomically persists settings via a temporary file and replace move.
    public func save(_ settings: AppSettings) {
        let normalized = normalizeForSave(settings)
        lock.lock()
        defer { lock.unlock() }

        do {
            let directory = fileURL.deletingLastPathComponent()
            try FileManager.default.createDirectory(at: directory, withIntermediateDirectories: true)

            let encoder = JSONEncoder()
            encoder.outputFormatting = [.prettyPrinted, .sortedKeys]
            let data = try encoder.encode(normalized)

            let tempURL = directory.appendingPathComponent("settings.\(UUID().uuidString).tmp")
            try data.write(to: tempURL, options: .atomic)
            _ = try FileManager.default.replaceItemAt(fileURL, withItemAt: tempURL)
        } catch {
            // Best-effort atomic fallback if destination did not exist yet
            do {
                let encoder = JSONEncoder()
                encoder.outputFormatting = [.prettyPrinted, .sortedKeys]
                let data = try encoder.encode(normalized)
                try data.write(to: fileURL, options: .atomic)
            } catch {
                // Ignore read-only path errors cleanly
            }
        }
    }

    private func normalizeAndClamp(_ loaded: AppSettings) -> AppSettings {
        let v = virtualScreenBoundsProvider()
        let hasSavedPosition = loaded.windowLeft != nil || loaded.windowTop != nil
        let clamped = WindowBoundsClamper.clamp(
            savedLeft: loaded.windowLeft,
            savedTop: loaded.windowTop,
            savedWidth: loaded.windowWidth,
            savedHeight: loaded.windowHeight,
            virtualLeft: v.left,
            virtualTop: v.top,
            virtualWidth: v.width,
            virtualHeight: v.height
        )

        return AppSettings(
            windowLeft: hasSavedPosition ? clamped.left : nil,
            windowTop: hasSavedPosition ? clamped.top : nil,
            windowWidth: clamped.width,
            windowHeight: clamped.height,
            alwaysOnTop: loaded.alwaysOnTop,
            samplingIntervalMs: AppSettings.normalizeSamplingIntervalMs(loaded.samplingIntervalMs),
            coreDisplayMode: loaded.coreDisplayMode,
            savedRemoteDevices: AppSettings.normalizeSavedRemoteDevices(loaded.savedRemoteDevices),
            workspaceLayout: loaded.workspaceLayout.map { PaneWorkspaceEngine.normalize($0) }
        )
    }

    private func normalizeForSave(_ source: AppSettings) -> AppSettings {
        let safeWidth = source.windowWidth.isFinite ? max(WindowBoundsClamper.minWidth, source.windowWidth) : 1240.0
        let safeHeight = source.windowHeight.isFinite ? max(WindowBoundsClamper.minHeight, source.windowHeight) : 780.0
        let safeLeft = source.windowLeft.flatMap { $0.isFinite ? $0 : nil }
        let safeTop = source.windowTop.flatMap { $0.isFinite ? $0 : nil }

        return AppSettings(
            windowLeft: safeLeft,
            windowTop: safeTop,
            windowWidth: safeWidth,
            windowHeight: safeHeight,
            alwaysOnTop: source.alwaysOnTop,
            samplingIntervalMs: AppSettings.normalizeSamplingIntervalMs(source.samplingIntervalMs),
            coreDisplayMode: source.coreDisplayMode,
            savedRemoteDevices: AppSettings.normalizeSavedRemoteDevices(source.savedRemoteDevices),
            workspaceLayout: source.workspaceLayout.map { PaneWorkspaceEngine.normalize($0) }
        )
    }

    private static func currentVirtualScreenBounds() -> WindowBounds {
        let screens = NSScreen.screens
        guard !screens.isEmpty else {
            return WindowBounds(left: 0, top: 0, width: 1920, height: 1080)
        }

        let unionRect = screens.map(\.visibleFrame).reduce(screens[0].visibleFrame) { $0.union($1) }
        guard unionRect.width >= WindowBoundsClamper.minWidth,
              unionRect.height >= WindowBoundsClamper.minHeight else {
            return WindowBounds(left: 0, top: 0, width: 1920, height: 1080)
        }
        return WindowBounds(
            left: Double(unionRect.origin.x),
            top: Double(unionRect.origin.y),
            width: Double(unionRect.width),
            height: Double(unionRect.height)
        )
    }
}
