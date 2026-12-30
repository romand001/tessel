import Foundation

/// Toggle mode for the Compact Core Matrix on the CPU card.
public enum CoreDisplayMode: String, Codable, Equatable, Sendable, CaseIterable {
    case physical = "Physical"
    case logical = "Logical"
}

/// Built-in visual theme presets synchronized with `shared/design-tokens.json`.
public enum ThemePresetId: String, Codable, Equatable, Sendable, CaseIterable {
    case obsidianDark = "ObsidianDark"
    case midnightSlate = "MidnightSlate"
    case daylightLight = "DaylightLight"
    case highContrast = "HighContrast"
}

/// Built-in primary accent color overrides synchronized with `shared/design-tokens.json`.
public enum AccentPresetId: String, Codable, Equatable, Sendable, CaseIterable {
    case cyan = "Cyan"
    case indigo = "Indigo"
    case emerald = "Emerald"
    case amber = "Amber"
    case rose = "Rose"
}

/// UI typography and spacing scale presets.
public enum UiScalePreset: String, Codable, Equatable, Sendable, CaseIterable {
    case compact = "Compact"
    case standard = "Standard"
    case comfortable = "Comfortable"
}

/// Temperature display unit preference.
public enum TemperatureUnit: String, Codable, Equatable, Sendable, CaseIterable {
    case celsius = "Celsius"
    case fahrenheit = "Fahrenheit"
}

/// Network throughput display unit preference.
public enum NetworkUnit: String, Codable, Equatable, Sendable, CaseIterable {
    case bitsPerSecond = "BitsPerSecond"
    case bytesPerSecond = "BytesPerSecond"
}

/// Left-rail navigation tabs inside the Settings modal.
public enum SettingsTabId: String, Codable, Equatable, Sendable, CaseIterable {
    case general = "General"
    case appearance = "Appearance"
    case telemetry = "Telemetry"
    case notifications = "Notifications"
    case shortcuts = "Shortcuts"
    case updatesAbout = "UpdatesAbout"
}

/// Persisted metadata for a paired remote Tessel agent (tokens live in macOS Keychain, never in settings.json).
public struct SavedRemoteDevice: Codable, Equatable, Identifiable, Sendable {
    public var id: String { deviceId }
    public var deviceId: String
    public var displayName: String
    public var host: String
    public var port: Int
    public var certificateFingerprintSha256: String
    public var osKind: String?
    public var sshUsername: String?
    public var sshPort: Int?

    public init(
        deviceId: String,
        displayName: String,
        host: String,
        port: Int = TesselWireConstants.defaultPort,
        certificateFingerprintSha256: String,
        osKind: String? = nil,
        sshUsername: String? = nil,
        sshPort: Int? = nil
    ) {
        self.deviceId = deviceId
        self.displayName = displayName
        self.host = host
        self.port = (port >= 1 && port <= 65535) ? port : TesselWireConstants.defaultPort
        self.certificateFingerprintSha256 = RemoteEndpointHelpers.normalizeFingerprint(certificateFingerprintSha256)
        self.osKind = osKind
        let trimmedUser = sshUsername?.trimmingCharacters(in: .whitespacesAndNewlines)
        self.sshUsername = (trimmedUser?.isEmpty == false) ? trimmedUser : nil
        self.sshPort = sshPort.flatMap { (1...65535).contains($0) ? $0 : nil }
    }
}

/// User preferences persisted locally between launches.
public struct AppSettings: Codable, Equatable, Sendable {
    public static let fastIntervalMs: Int = 500
    public static let defaultIntervalMs: Int = 1000
    public static let slowIntervalMs: Int = 2000
    public static let defaultHistoryWindowSeconds: Int = 60
    public static let defaultNotificationCooldownSeconds: Int = 60
    public static let maxRecentCommands: Int = 10

    public static let supportedHistoryWindowsSeconds: [Int] = [30, 60, 120, 300]
    public static let coreNonNpuTiles: [DashboardTileId] = [.cpu, .gpu, .memory, .thermalsPower, .storage, .network]

    public var windowLeft: Double?
    public var windowTop: Double?
    public var windowWidth: Double
    public var windowHeight: Double
    public var alwaysOnTop: Bool
    public var samplingIntervalMs: Int
    public var coreDisplayMode: CoreDisplayMode
    public var savedRemoteDevices: [SavedRemoteDevice]
    public var workspaceLayout: WorkspaceState?

    // General lifecycle preferences
    public var restoreWorkspaceLayout: Bool
    public var launchOnStartup: Bool
    public var minimizeToTray: Bool

    // Appearance preferences
    public var themeId: ThemePresetId
    public var accentId: AccentPresetId
    public var uiScale: UiScalePreset
    public var showSparklineFill: Bool
    public var showHeatmapGlow: Bool

    // Telemetry & Units preferences
    public var temperatureUnit: TemperatureUnit
    public var networkUnit: NetworkUnit
    public var historyWindowSeconds: Int
    public var warmTempC: Double
    public var hotTempC: Double
    public var warmLoadPercent: Double
    public var hotLoadPercent: Double
    public var hiddenTiles: [DashboardTileId]

    // OS-native Notification preferences
    public var notificationsEnabled: Bool
    public var notificationCooldownSeconds: Int
    public var notifyOnThermalAlert: Bool
    public var thermalAlertTempC: Double
    public var notifyOnRemoteDisconnect: Bool
    public var notifyOnAppUpdate: Bool

    // Customizable Keyboard Shortcuts
    public var customShortcuts: [String: String]

    // GitHub Release Update preferences
    public var autoCheckUpdates: Bool
    public var includePrereleases: Bool

    // Command Palette MRU
    public var recentCommandIds: [String]

    private enum CodingKeys: String, CodingKey {
        case windowLeft, windowTop, windowWidth, windowHeight, alwaysOnTop, samplingIntervalMs, coreDisplayMode
        case savedRemoteDevices, workspaceLayout
        case restoreWorkspaceLayout, launchOnStartup, minimizeToTray
        case themeId, accentId, uiScale, showSparklineFill, showHeatmapGlow
        case temperatureUnit, networkUnit, historyWindowSeconds, warmTempC, hotTempC, warmLoadPercent, hotLoadPercent, hiddenTiles
        case notificationsEnabled, notificationCooldownSeconds, notifyOnThermalAlert, thermalAlertTempC, notifyOnRemoteDisconnect, notifyOnAppUpdate
        case customShortcuts, autoCheckUpdates, includePrereleases, recentCommandIds
    }

    public init(
        windowLeft: Double? = nil,
        windowTop: Double? = nil,
        windowWidth: Double = 1240,
        windowHeight: Double = 780,
        alwaysOnTop: Bool = false,
        samplingIntervalMs: Int = AppSettings.defaultIntervalMs,
        coreDisplayMode: CoreDisplayMode = .physical,
        savedRemoteDevices: [SavedRemoteDevice] = [],
        workspaceLayout: WorkspaceState? = nil,
        restoreWorkspaceLayout: Bool = true,
        launchOnStartup: Bool = false,
        minimizeToTray: Bool = false,
        themeId: ThemePresetId = .obsidianDark,
        accentId: AccentPresetId = .cyan,
        uiScale: UiScalePreset = .standard,
        showSparklineFill: Bool = true,
        showHeatmapGlow: Bool = true,
        temperatureUnit: TemperatureUnit = .celsius,
        networkUnit: NetworkUnit = .bitsPerSecond,
        historyWindowSeconds: Int = AppSettings.defaultHistoryWindowSeconds,
        warmTempC: Double = ThermalThresholdClassifier.warmTempC,
        hotTempC: Double = ThermalThresholdClassifier.hotTempC,
        warmLoadPercent: Double = ThermalThresholdClassifier.warmLoadPercent,
        hotLoadPercent: Double = ThermalThresholdClassifier.hotLoadPercent,
        hiddenTiles: [DashboardTileId] = [],
        notificationsEnabled: Bool = false,
        notificationCooldownSeconds: Int = AppSettings.defaultNotificationCooldownSeconds,
        notifyOnThermalAlert: Bool = true,
        thermalAlertTempC: Double = ThermalThresholdClassifier.hotTempC,
        notifyOnRemoteDisconnect: Bool = true,
        notifyOnAppUpdate: Bool = true,
        customShortcuts: [String: String] = [:],
        autoCheckUpdates: Bool = true,
        includePrereleases: Bool = false,
        recentCommandIds: [String] = []
    ) {
        self.windowLeft = windowLeft
        self.windowTop = windowTop
        self.windowWidth = windowWidth
        self.windowHeight = windowHeight
        self.alwaysOnTop = alwaysOnTop
        self.samplingIntervalMs = samplingIntervalMs
        self.coreDisplayMode = coreDisplayMode
        self.savedRemoteDevices = savedRemoteDevices
        self.workspaceLayout = workspaceLayout
        self.restoreWorkspaceLayout = restoreWorkspaceLayout
        self.launchOnStartup = launchOnStartup
        self.minimizeToTray = minimizeToTray
        self.themeId = themeId
        self.accentId = accentId
        self.uiScale = uiScale
        self.showSparklineFill = showSparklineFill
        self.showHeatmapGlow = showHeatmapGlow
        self.temperatureUnit = temperatureUnit
        self.networkUnit = networkUnit
        self.historyWindowSeconds = historyWindowSeconds
        self.warmTempC = warmTempC
        self.hotTempC = hotTempC
        self.warmLoadPercent = warmLoadPercent
        self.hotLoadPercent = hotLoadPercent
        self.hiddenTiles = hiddenTiles
        self.notificationsEnabled = notificationsEnabled
        self.notificationCooldownSeconds = notificationCooldownSeconds
        self.notifyOnThermalAlert = notifyOnThermalAlert
        self.thermalAlertTempC = thermalAlertTempC
        self.notifyOnRemoteDisconnect = notifyOnRemoteDisconnect
        self.notifyOnAppUpdate = notifyOnAppUpdate
        self.customShortcuts = customShortcuts
        self.autoCheckUpdates = autoCheckUpdates
        self.includePrereleases = includePrereleases
        self.recentCommandIds = recentCommandIds
    }

    /// Backward-compatible decoder so existing `settings.json` files without new fields load cleanly.
    public init(from decoder: Decoder) throws {
        let c = try decoder.container(keyedBy: CodingKeys.self)
        self.windowLeft = try c.decodeIfPresent(Double.self, forKey: .windowLeft)
        self.windowTop = try c.decodeIfPresent(Double.self, forKey: .windowTop)
        self.windowWidth = try c.decodeIfPresent(Double.self, forKey: .windowWidth) ?? 1240
        self.windowHeight = try c.decodeIfPresent(Double.self, forKey: .windowHeight) ?? 780
        self.alwaysOnTop = try c.decodeIfPresent(Bool.self, forKey: .alwaysOnTop) ?? false
        self.samplingIntervalMs = try c.decodeIfPresent(Int.self, forKey: .samplingIntervalMs) ?? AppSettings.defaultIntervalMs
        self.coreDisplayMode = try c.decodeIfPresent(CoreDisplayMode.self, forKey: .coreDisplayMode) ?? .physical
        self.savedRemoteDevices = try c.decodeIfPresent([SavedRemoteDevice].self, forKey: .savedRemoteDevices) ?? []
        self.workspaceLayout = try c.decodeIfPresent(WorkspaceState.self, forKey: .workspaceLayout)
        self.restoreWorkspaceLayout = try c.decodeIfPresent(Bool.self, forKey: .restoreWorkspaceLayout) ?? true
        self.launchOnStartup = try c.decodeIfPresent(Bool.self, forKey: .launchOnStartup) ?? false
        self.minimizeToTray = try c.decodeIfPresent(Bool.self, forKey: .minimizeToTray) ?? false
        self.themeId = try c.decodeIfPresent(ThemePresetId.self, forKey: .themeId) ?? .obsidianDark
        self.accentId = try c.decodeIfPresent(AccentPresetId.self, forKey: .accentId) ?? .cyan
        self.uiScale = try c.decodeIfPresent(UiScalePreset.self, forKey: .uiScale) ?? .standard
        self.showSparklineFill = try c.decodeIfPresent(Bool.self, forKey: .showSparklineFill) ?? true
        self.showHeatmapGlow = try c.decodeIfPresent(Bool.self, forKey: .showHeatmapGlow) ?? true
        self.temperatureUnit = try c.decodeIfPresent(TemperatureUnit.self, forKey: .temperatureUnit) ?? .celsius
        self.networkUnit = try c.decodeIfPresent(NetworkUnit.self, forKey: .networkUnit) ?? .bitsPerSecond
        self.historyWindowSeconds = try c.decodeIfPresent(Int.self, forKey: .historyWindowSeconds) ?? AppSettings.defaultHistoryWindowSeconds
        self.warmTempC = try c.decodeIfPresent(Double.self, forKey: .warmTempC) ?? ThermalThresholdClassifier.warmTempC
        self.hotTempC = try c.decodeIfPresent(Double.self, forKey: .hotTempC) ?? ThermalThresholdClassifier.hotTempC
        self.warmLoadPercent = try c.decodeIfPresent(Double.self, forKey: .warmLoadPercent) ?? ThermalThresholdClassifier.warmLoadPercent
        self.hotLoadPercent = try c.decodeIfPresent(Double.self, forKey: .hotLoadPercent) ?? ThermalThresholdClassifier.hotLoadPercent
        self.hiddenTiles = try c.decodeIfPresent([DashboardTileId].self, forKey: .hiddenTiles) ?? []
        self.notificationsEnabled = try c.decodeIfPresent(Bool.self, forKey: .notificationsEnabled) ?? false
        self.notificationCooldownSeconds = try c.decodeIfPresent(Int.self, forKey: .notificationCooldownSeconds) ?? AppSettings.defaultNotificationCooldownSeconds
        self.notifyOnThermalAlert = try c.decodeIfPresent(Bool.self, forKey: .notifyOnThermalAlert) ?? true
        self.thermalAlertTempC = try c.decodeIfPresent(Double.self, forKey: .thermalAlertTempC) ?? ThermalThresholdClassifier.hotTempC
        self.notifyOnRemoteDisconnect = try c.decodeIfPresent(Bool.self, forKey: .notifyOnRemoteDisconnect) ?? true
        self.notifyOnAppUpdate = try c.decodeIfPresent(Bool.self, forKey: .notifyOnAppUpdate) ?? true
        self.customShortcuts = try c.decodeIfPresent([String: String].self, forKey: .customShortcuts) ?? [:]
        self.autoCheckUpdates = try c.decodeIfPresent(Bool.self, forKey: .autoCheckUpdates) ?? true
        self.includePrereleases = try c.decodeIfPresent(Bool.self, forKey: .includePrereleases) ?? false
        self.recentCommandIds = try c.decodeIfPresent([String].self, forKey: .recentCommandIds) ?? []
    }

    /// Normalizes a persisted or requested interval to one of the supported cadences (500, 1000, 2000 ms).
    public static func normalizeSamplingIntervalMs(_ ms: Int) -> Int {
        if ms <= 750 { return fastIntervalMs }
        if ms >= 1500 { return slowIntervalMs }
        return defaultIntervalMs
    }

    public static func normalizeHistoryWindowSeconds(_ seconds: Int) -> Int {
        if seconds <= 45 { return 30 }
        if seconds <= 90 { return 60 }
        if seconds <= 210 { return 120 }
        return 300
    }

    public static func normalizeNotificationCooldownSeconds(_ seconds: Int) -> Int {
        guard seconds > 0 else { return defaultNotificationCooldownSeconds }
        return min(max(seconds, 10), 3600)
    }

    public static func normalizeThermalAlertTempC(_ tempC: Double) -> Double {
        guard tempC.isFinite, tempC > 0 else { return ThermalThresholdClassifier.hotTempC }
        return min(max(tempC.rounded(.toNearestOrEven), 40.0), 115.0)
    }

    public static func normalizeThresholdPair(
        warm: Double,
        hot: Double,
        minVal: Double,
        maxVal: Double,
        defaultWarm: Double,
        defaultHot: Double
    ) -> (warm: Double, hot: Double) {
        var w = (warm.isFinite && warm > 0) ? min(max(warm.rounded(.toNearestOrEven), minVal), maxVal - 5.0) : defaultWarm
        var h = (hot.isFinite && hot > 0) ? min(max(hot.rounded(.toNearestOrEven), minVal + 5.0), maxVal) : defaultHot
        if h <= w {
            h = min(maxVal, w + 5.0)
            if h <= w { w = max(minVal, h - 5.0) }
        }
        return (w, h)
    }

    public static func normalizeHiddenTiles(_ hiddenTiles: [DashboardTileId]) -> [DashboardTileId] {
        var set = Set(hiddenTiles)
        let anyCoreVisible = coreNonNpuTiles.contains { !set.contains($0) }
        if !anyCoreVisible {
            set.remove(.cpu)
        }
        let allOrder: [DashboardTileId] = [.cpu, .gpu, .memory, .thermalsPower, .storage, .network, .npu]
        return allOrder.filter { set.contains($0) }
    }

    public static func normalizeCustomShortcuts(_ shortcuts: [String: String]) -> [String: String] {
        var result: [String: String] = [:]
        for (rawId, rawChord) in shortcuts {
            let id = rawId.trimmingCharacters(in: .whitespacesAndNewlines)
            guard CommandPaletteEngine.isKnownCommand(id) else { continue }
            let trimmedChord = rawChord.trimmingCharacters(in: .whitespacesAndNewlines)
            if trimmedChord.isEmpty {
                result[id] = ""
            } else if let parsed = ShortcutChord.parse(trimmedChord) {
                result[id] = parsed.toCanonicalString()
            }
        }
        return result
    }

    public static func normalizeRecentCommandIds(_ recentIds: [String]) -> [String] {
        var result: [String] = []
        var seen = Set<String>()
        for raw in recentIds {
            let id = raw.trimmingCharacters(in: .whitespacesAndNewlines)
            if CommandPaletteEngine.isKnownCommand(id), seen.insert(id).inserted {
                result.append(id)
                if result.count >= maxRecentCommands { break }
            }
        }
        return result
    }

    public func resolveVisibleTiles(includeNpu: Bool) -> [DashboardTileId] {
        let hidden = Set(AppSettings.normalizeHiddenTiles(hiddenTiles))
        var visible = AppSettings.coreNonNpuTiles.filter { !hidden.contains($0) }
        if includeNpu && !hidden.contains(.npu) {
            visible.append(.npu)
        }
        if visible.isEmpty {
            visible.append(.cpu)
        }
        return visible
    }

    /// Sanitizes saved remote device metadata (deduplicating by deviceId and normalizing port/fingerprint).
    public static func normalizeSavedRemoteDevices(_ devices: [SavedRemoteDevice]) -> [SavedRemoteDevice] {
        var result: [SavedRemoteDevice] = []
        var seen = Set<String>()
        for d in devices {
            let id = d.deviceId.trimmingCharacters(in: .whitespacesAndNewlines)
            let host = d.host.trimmingCharacters(in: .whitespacesAndNewlines)
            guard !id.isEmpty, !host.isEmpty, id != PaneWorkspaceEngine.localDeviceId, seen.insert(id).inserted else {
                continue
            }
            let display = d.displayName.trimmingCharacters(in: .whitespacesAndNewlines)
            result.append(SavedRemoteDevice(
                deviceId: id,
                displayName: display.isEmpty ? host : display,
                host: host,
                port: d.port,
                certificateFingerprintSha256: d.certificateFingerprintSha256,
                osKind: d.osKind,
                sshUsername: d.sshUsername,
                sshPort: d.sshPort
            ))
        }
        return result
    }
}

/// Immutable rectangular bounds for clamping persisted window positions safely to visible displays.
public struct WindowBounds: Equatable, Sendable {
    public let left: Double
    public let top: Double
    public let width: Double
    public let height: Double

    public init(left: Double, top: Double, width: Double, height: Double) {
        self.left = left
        self.top = top
        self.width = width
        self.height = height
    }
}

/// Ensures restored window bounds stay within minimum dimensions and visible screen area.
public enum WindowBoundsClamper {
    public static let minWidth: Double = 240.0
    public static let minHeight: Double = 320.0
    private static let minVisibleEdge: Double = 80.0

    /// Clamps saved window coordinates against virtual screen bounds so the window never opens off-screen.
    public static func clamp(
        savedLeft: Double?,
        savedTop: Double?,
        savedWidth: Double,
        savedHeight: Double,
        virtualLeft: Double,
        virtualTop: Double,
        virtualWidth: Double,
        virtualHeight: Double
    ) -> WindowBounds {
        let safeVirtualLeft = virtualLeft.isFinite ? virtualLeft : 0.0
        let safeVirtualTop = virtualTop.isFinite ? virtualTop : 0.0
        let safeVirtualWidth = virtualWidth.isFinite ? max(minWidth, virtualWidth) : 1240.0
        let safeVirtualHeight = virtualHeight.isFinite ? max(minHeight, virtualHeight) : 780.0

        let width = savedWidth.isFinite
            ? min(max(savedWidth, minWidth), safeVirtualWidth)
            : min(1240.0, safeVirtualWidth)

        let height = savedHeight.isFinite
            ? min(max(savedHeight, minHeight), safeVirtualHeight)
            : min(780.0, safeVirtualHeight)

        // Center within virtual screen when no prior position exists
        let rawLeft: Double
        if let l = savedLeft, l.isFinite {
            rawLeft = l
        } else {
            rawLeft = safeVirtualLeft + (safeVirtualWidth - width) / 2.0
        }

        let rawTop: Double
        if let t = savedTop, t.isFinite {
            rawTop = t
        } else {
            rawTop = safeVirtualTop + (safeVirtualHeight - height) / 2.0
        }

        // Keep at least minVisibleEdge points inside the virtual screen and top bar reachable
        let maxLeft = safeVirtualLeft + safeVirtualWidth - min(minVisibleEdge, width)
        let minLeft = safeVirtualLeft - width + min(minVisibleEdge, width)
        let maxTop = safeVirtualTop + safeVirtualHeight - min(minVisibleEdge, height)

        let clampedLeft = min(max(rawLeft, minLeft), maxLeft)
        let clampedTop = min(max(rawTop, safeVirtualTop), max(safeVirtualTop, maxTop))

        return WindowBounds(left: clampedLeft, top: clampedTop, width: width, height: height)
    }
}
