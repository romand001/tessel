import Foundation

/// Stable command identifiers shared identically across Windows and macOS Command Palette & Shortcut systems.
public enum CommandIds {
    public static let openCommandPalette = "app.open-command-palette"
    public static let openSettings = "app.open-settings"
    public static let settingsGeneral = "settings.tab-general"
    public static let settingsAppearance = "settings.tab-appearance"
    public static let settingsTelemetry = "settings.tab-telemetry"
    public static let settingsNotifications = "settings.tab-notifications"
    public static let settingsShortcuts = "settings.tab-shortcuts"
    public static let settingsUpdatesAbout = "settings.tab-updates"
    public static let toggleAlwaysOnTop = "app.toggle-always-on-top"
    public static let checkForUpdates = "app.check-updates"
    public static let restartApp = "app.restart"
    public static let quitApp = "app.quit"

    public static let openDeviceSelector = "nav.open-devices"
    public static let openProcessPicker = "nav.open-processes"
    public static let refreshSensors = "nav.refresh-sensors"
    public static let copySnapshot = "nav.copy-snapshot"
    public static let openSettingsFolder = "nav.open-settings-folder"

    public static let toggleMaximizePane = "pane.toggle-maximize"
    public static let closePane = "pane.close"
    public static let resetWorkspaceSinglePane = "pane.reset-single"
    public static let resetWindowBounds = "window.reset-bounds"
    public static let focusPaneLeft = "pane.focus-left"
    public static let focusPaneRight = "pane.focus-right"
    public static let focusPaneUp = "pane.focus-up"
    public static let focusPaneDown = "pane.focus-down"
    public static let movePaneLeft = "pane.move-left"
    public static let movePaneRight = "pane.move-right"
    public static let movePaneUp = "pane.move-up"
    public static let movePaneDown = "pane.move-down"
    public static let resizePaneGrow = "pane.resize-grow"
    public static let resizePaneShrink = "pane.resize-shrink"

    public static let cadenceFast = "telemetry.cadence-500"
    public static let cadenceDefault = "telemetry.cadence-1000"
    public static let cadenceSlow = "telemetry.cadence-2000"
    public static let toggleCoreDisplayMode = "telemetry.toggle-cores"
    public static let toggleTemperatureUnit = "telemetry.toggle-temp-unit"
    public static let clearHistory = "telemetry.clear-history"
    public static let togglePausePolling = "telemetry.toggle-pause"

    public static let themeObsidianDark = "theme.obsidian-dark"
    public static let themeMidnightSlate = "theme.midnight-slate"
    public static let themeDaylightLight = "theme.daylight-light"
    public static let themeHighContrast = "theme.high-contrast"
}

/// Canonical metadata for an executable Tessel command.
public struct CommandDefinition: Equatable, Identifiable, Sendable {
    public let id: String
    public let title: String
    public let category: String
    public let keywords: String
    public let defaultShortcut: String
    public let showInPalette: Bool
    public let allowShortcut: Bool

    public init(
        id: String,
        title: String,
        category: String,
        keywords: String,
        defaultShortcut: String,
        showInPalette: Bool = true,
        allowShortcut: Bool = true
    ) {
        self.id = id
        self.title = title
        self.category = category
        self.keywords = keywords
        self.defaultShortcut = defaultShortcut
        self.showInPalette = showInPalette
        self.allowShortcut = allowShortcut
    }
}

/// Pure deterministic Command Palette catalog, fuzzy matcher, and MRU helper matching C# identically.
public enum CommandPaletteEngine {
    public static let categorySettingsApp = "Settings & App"
    public static let categoryNavigation = "Navigation & Tools"
    public static let categoryWorkspace = "Workspace & Panes"
    public static let categoryTelemetry = "Telemetry & Display"

    public static let catalog: [CommandDefinition] = [
        // Settings & App
        CommandDefinition(id: CommandIds.openCommandPalette, title: "Open Command Palette", category: categorySettingsApp, keywords: "palette commands search actions", defaultShortcut: "Primary+Shift+P", showInPalette: false, allowShortcut: true),
        CommandDefinition(id: CommandIds.openSettings, title: "Open Settings", category: categorySettingsApp, keywords: "preferences config customize options", defaultShortcut: "Primary+Comma"),
        CommandDefinition(id: CommandIds.settingsGeneral, title: "Settings: General", category: categorySettingsApp, keywords: "startup tray cadence reset preferences", defaultShortcut: ""),
        CommandDefinition(id: CommandIds.settingsAppearance, title: "Settings: Appearance", category: categorySettingsApp, keywords: "theme colors accent dark light scale sparkline heatmap", defaultShortcut: ""),
        CommandDefinition(id: CommandIds.settingsTelemetry, title: "Settings: Telemetry", category: categorySettingsApp, keywords: "units celsius fahrenheit network bits bytes history thresholds tiles", defaultShortcut: ""),
        CommandDefinition(id: CommandIds.settingsNotifications, title: "Settings: Notifications", category: categorySettingsApp, keywords: "alerts thermal disconnect updates cooldown toast", defaultShortcut: ""),
        CommandDefinition(id: CommandIds.settingsShortcuts, title: "Settings: Shortcuts", category: categorySettingsApp, keywords: "keybindings hotkeys keys remap", defaultShortcut: ""),
        CommandDefinition(id: CommandIds.settingsUpdatesAbout, title: "Settings: Updates & About", category: categorySettingsApp, keywords: "version release github download changelog", defaultShortcut: ""),
        CommandDefinition(id: CommandIds.toggleAlwaysOnTop, title: "Toggle Always on Top", category: categorySettingsApp, keywords: "pin float window topmost", defaultShortcut: "Primary+T"),
        CommandDefinition(id: CommandIds.checkForUpdates, title: "Check for Updates", category: categorySettingsApp, keywords: "github release version download upgrade", defaultShortcut: ""),
        CommandDefinition(id: CommandIds.restartApp, title: "Restart Tessel", category: categorySettingsApp, keywords: "relaunch reboot reload app", defaultShortcut: ""),
        CommandDefinition(id: CommandIds.quitApp, title: "Quit Tessel", category: categorySettingsApp, keywords: "exit close terminate app", defaultShortcut: ""),

        // Navigation & Tools
        CommandDefinition(id: CommandIds.openDeviceSelector, title: "Open Device Selector", category: categoryNavigation, keywords: "remote server ssh lan mdns add pane pair", defaultShortcut: "Primary+N"),
        CommandDefinition(id: CommandIds.openProcessPicker, title: "Open Process Picker", category: categoryNavigation, keywords: "processes tasks inspect pid cpu memory", defaultShortcut: "Primary+P"),
        CommandDefinition(id: CommandIds.refreshSensors, title: "Refresh Local & Remote Sensors", category: categoryNavigation, keywords: "sample poll reload hardware telemetry now", defaultShortcut: "F5"),
        CommandDefinition(id: CommandIds.copySnapshot, title: "Copy System Telemetry Snapshot", category: categoryNavigation, keywords: "clipboard diagnostics export json summary", defaultShortcut: ""),
        CommandDefinition(id: CommandIds.openSettingsFolder, title: "Open Settings File in Explorer / Finder", category: categoryNavigation, keywords: "settings.json folder directory reveal", defaultShortcut: ""),

        // Workspace & Panes
        CommandDefinition(id: CommandIds.toggleMaximizePane, title: "Toggle Maximize Focused Pane", category: categoryWorkspace, keywords: "zoom expand restore split", defaultShortcut: "Primary+E"),
        CommandDefinition(id: CommandIds.closePane, title: "Close Focused Pane", category: categoryWorkspace, keywords: "remove split window", defaultShortcut: "Primary+W"),
        CommandDefinition(id: CommandIds.resetWorkspaceSinglePane, title: "Reset Workspace to Single Local Pane", category: categoryWorkspace, keywords: "clear splits local only layout", defaultShortcut: ""),
        CommandDefinition(id: CommandIds.resetWindowBounds, title: "Reset Window Size & Position", category: categoryWorkspace, keywords: "center default 1240x780 geometry", defaultShortcut: ""),
        CommandDefinition(id: CommandIds.focusPaneLeft, title: "Focus Pane: Left", category: categoryWorkspace, keywords: "navigate split left", defaultShortcut: "Alt+Left"),
        CommandDefinition(id: CommandIds.focusPaneRight, title: "Focus Pane: Right", category: categoryWorkspace, keywords: "navigate split right", defaultShortcut: "Alt+Right"),
        CommandDefinition(id: CommandIds.focusPaneUp, title: "Focus Pane: Up", category: categoryWorkspace, keywords: "navigate split up", defaultShortcut: "Alt+Up"),
        CommandDefinition(id: CommandIds.focusPaneDown, title: "Focus Pane: Down", category: categoryWorkspace, keywords: "navigate split down", defaultShortcut: "Alt+Down"),
        CommandDefinition(id: CommandIds.movePaneLeft, title: "Move Pane: Left", category: categoryWorkspace, keywords: "swap structural split left", defaultShortcut: "Alt+Shift+Left", showInPalette: false),
        CommandDefinition(id: CommandIds.movePaneRight, title: "Move Pane: Right", category: categoryWorkspace, keywords: "swap structural split right", defaultShortcut: "Alt+Shift+Right", showInPalette: false),
        CommandDefinition(id: CommandIds.movePaneUp, title: "Move Pane: Up", category: categoryWorkspace, keywords: "swap structural split up", defaultShortcut: "Alt+Shift+Up", showInPalette: false),
        CommandDefinition(id: CommandIds.movePaneDown, title: "Move Pane: Down", category: categoryWorkspace, keywords: "swap structural split down", defaultShortcut: "Alt+Shift+Down", showInPalette: false),
        CommandDefinition(id: CommandIds.resizePaneGrow, title: "Resize Focused Pane: Grow", category: categoryWorkspace, keywords: "bigger wider taller split", defaultShortcut: "Alt+Plus", showInPalette: false),
        CommandDefinition(id: CommandIds.resizePaneShrink, title: "Resize Focused Pane: Shrink", category: categoryWorkspace, keywords: "smaller narrower split", defaultShortcut: "Alt+Minus", showInPalette: false),

        // Telemetry & Display
        CommandDefinition(id: CommandIds.cadenceFast, title: "Sampling Cadence: 0.5s (Fast)", category: categoryTelemetry, keywords: "interval 500ms refresh rate poll", defaultShortcut: ""),
        CommandDefinition(id: CommandIds.cadenceDefault, title: "Sampling Cadence: 1s (Default)", category: categoryTelemetry, keywords: "interval 1000ms refresh rate poll", defaultShortcut: ""),
        CommandDefinition(id: CommandIds.cadenceSlow, title: "Sampling Cadence: 2s (Slow)", category: categoryTelemetry, keywords: "interval 2000ms refresh rate poll", defaultShortcut: ""),
        CommandDefinition(id: CommandIds.toggleCoreDisplayMode, title: "Toggle CPU Cores: Physical / Logical", category: categoryTelemetry, keywords: "threads smt hyperthreading silicon die", defaultShortcut: ""),
        CommandDefinition(id: CommandIds.toggleTemperatureUnit, title: "Toggle Temperature Unit (°C / °F)", category: categoryTelemetry, keywords: "celsius fahrenheit thermal unit", defaultShortcut: ""),
        CommandDefinition(id: CommandIds.clearHistory, title: "Clear Telemetry History Graphs", category: categoryTelemetry, keywords: "reset sparklines ring buffer clear", defaultShortcut: ""),
        CommandDefinition(id: CommandIds.togglePausePolling, title: "Pause / Resume Live Polling", category: categoryTelemetry, keywords: "freeze stop start live telemetry", defaultShortcut: ""),
        CommandDefinition(id: CommandIds.themeObsidianDark, title: "Switch Theme: Obsidian Dark", category: categoryTelemetry, keywords: "appearance dark default palette", defaultShortcut: ""),
        CommandDefinition(id: CommandIds.themeMidnightSlate, title: "Switch Theme: Midnight Slate", category: categoryTelemetry, keywords: "appearance dark blue navy palette", defaultShortcut: ""),
        CommandDefinition(id: CommandIds.themeDaylightLight, title: "Switch Theme: Daylight Light", category: categoryTelemetry, keywords: "appearance light white bright palette", defaultShortcut: ""),
        CommandDefinition(id: CommandIds.themeHighContrast, title: "Switch Theme: High Contrast", category: categoryTelemetry, keywords: "appearance accessibility black contrast palette", defaultShortcut: "")
    ]

    private static let catalogById: [String: CommandDefinition] = Dictionary(uniqueKeysWithValues: catalog.map { ($0.id, $0) })
    private static let paletteCommands: [CommandDefinition] = catalog.filter(\.showInPalette)

    public static func isKnownCommand(_ commandId: String?) -> Bool {
        guard let raw = commandId else { return false }
        let trimmed = raw.trimmingCharacters(in: .whitespacesAndNewlines)
        return !trimmed.isEmpty && catalogById[trimmed] != nil
    }

    public static func command(for commandId: String) -> CommandDefinition? {
        catalogById[commandId]
    }

    public static func search(query: String, recentCommandIds: [String] = []) -> [CommandDefinition] {
        let normalizedQuery = query.trimmingCharacters(in: .whitespacesAndNewlines).lowercased()
        var recentRank: [String: Int] = [:]
        for id in recentCommandIds {
            if let def = catalogById[id], def.showInPalette, recentRank[id] == nil {
                recentRank[id] = recentRank.count
            }
        }

        if normalizedQuery.isEmpty {
            var ordered: [CommandDefinition] = []
            for (id, _) in recentRank.sorted(by: { $0.value < $1.value }) {
                if let def = catalogById[id] { ordered.append(def) }
            }
            for cmd in paletteCommands where recentRank[cmd.id] == nil {
                ordered.append(cmd)
            }
            return ordered
        }

        var scored: [(command: CommandDefinition, score: Int, index: Int)] = []
        for (idx, cmd) in paletteCommands.enumerated() {
            let titleScore = scoreField(cmd.title.lowercased(), query: normalizedQuery)
            let keywordScore = (scoreField(cmd.keywords.lowercased(), query: normalizedQuery) * 8) / 10
            let categoryScore = (scoreField(cmd.category.lowercased(), query: normalizedQuery) * 6) / 10
            var best = max(titleScore, max(keywordScore, categoryScore))
            guard best > 0 else { continue }
            if recentRank[cmd.id] != nil { best += 10 }
            scored.append((cmd, best, idx))
        }

        scored.sort { a, b in
            if a.score != b.score { return a.score > b.score }
            return a.index < b.index
        }

        return scored.map(\.command)
    }

    public static func recordRecent(existing: [String], commandId: String, maxCount: Int = AppSettings.maxRecentCommands) -> [String] {
        var result: [String] = []
        if isKnownCommand(commandId) {
            result.append(commandId)
        }
        for id in existing {
            if result.count >= maxCount { break }
            if isKnownCommand(id) && !result.contains(id) {
                result.append(id)
            }
        }
        return result
    }

    private static func scoreField(_ field: String, query: String) -> Int {
        guard !field.isEmpty, !query.isEmpty else { return 0 }
        if field == query { return 1000 }
        if field.hasPrefix(query) { return max(700, 800 - (field.count - query.count)) }

        let fChars = Array(field)
        let qChars = Array(query)

        var wordIndex = 0
        for i in 0..<fChars.count {
            let isWordStart = i == 0 || isBoundary(fChars[i - 1])
            if isWordStart && !isBoundary(fChars[i]) {
                if i + qChars.count <= fChars.count && Array(fChars[i..<(i + qChars.count)]) == qChars {
                    return max(550, 650 - (wordIndex * 10))
                }
                wordIndex += 1
            }
        }

        if let range = field.range(of: query) {
            let subIdx = field.distance(from: field.startIndex, to: range.lowerBound)
            return max(350, 500 - (subIdx * 2))
        }

        var qIdx = 0
        var score = 200
        var lastMatch = -1
        for fIdx in 0..<fChars.count where qIdx < qChars.count {
            if fChars[fIdx] == qChars[qIdx] {
                if fIdx == 0 || isBoundary(fChars[fIdx - 1]) {
                    score += 25
                }
                if lastMatch >= 0 {
                    if fIdx == lastMatch + 1 {
                        score += 15
                    } else {
                        score -= (fIdx - lastMatch - 1)
                    }
                }
                lastMatch = fIdx
                qIdx += 1
            }
        }

        return qIdx == qChars.count ? max(1, score) : 0
    }

    private static func isBoundary(_ c: Character) -> Bool {
        c == " " || c == ":" || c == "-" || c == "/" || c == "(" || c == ")" || c == "." || c == "_"
    }
}
