import Combine
import Foundation
import TesselCore

/// Display row inside the `⌘⇧P` Command Palette modal.
public struct CommandPaletteItem: Identifiable, Equatable, Sendable {
    public let id: String
    public let title: String
    public let category: String
    public let shortcutDisplay: String
    public let isRecent: Bool

    public init(definition: CommandDefinition, shortcutDisplay: String, isRecent: Bool) {
        self.id = definition.id
        self.title = definition.title
        self.category = definition.category
        self.shortcutDisplay = shortcutDisplay
        self.isRecent = isRecent
    }
}

/// ViewModel backing the `⌘⇧P` fuzzy-searchable Command Palette with MRU ranking.
@MainActor
public final class CommandPaletteViewModel: ObservableObject {
    private var shortcutMap: ShortcutMap = .createDefaults()
    private var recentCommandIds: [String] = []

    @Published public var searchText: String = "" {
        didSet { rebuildResults() }
    }
    @Published public private(set) var filteredCommands: [CommandPaletteItem] = []
    @Published public var selectedCommandId: String?

    public var selectedItem: CommandPaletteItem? {
        guard let id = selectedCommandId else { return filteredCommands.first }
        return filteredCommands.first { $0.id == id } ?? filteredCommands.first
    }

    public init() {
        rebuildResults()
    }

    public func resetForOpen(shortcutMap: ShortcutMap, recentCommandIds: [String]) {
        self.shortcutMap = shortcutMap
        self.recentCommandIds = recentCommandIds
        self.searchText = ""
        rebuildResults()
    }

    public func updateContext(shortcutMap: ShortcutMap, recentCommandIds: [String]) {
        self.shortcutMap = shortcutMap
        self.recentCommandIds = recentCommandIds
        rebuildResults()
    }

    public func moveSelection(delta: Int) {
        guard !filteredCommands.isEmpty else {
            selectedCommandId = nil
            return
        }
        if let cur = selectedCommandId, let idx = filteredCommands.firstIndex(where: { $0.id == cur }) {
            let next = min(max(idx + delta, 0), filteredCommands.count - 1)
            selectedCommandId = filteredCommands[next].id
        } else {
            selectedCommandId = delta >= 0 ? filteredCommands.first?.id : filteredCommands.last?.id
        }
    }

    private func rebuildResults() {
        let matches = CommandPaletteEngine.search(query: searchText, recentCommandIds: recentCommandIds)
        let recentSet = Set(recentCommandIds)
        let showRecent = searchText.trimmingCharacters(in: .whitespacesAndNewlines).isEmpty

        filteredCommands = matches.map { def in
            let display = shortcutMap.chord(for: def.id).formatForMacOS()
            return CommandPaletteItem(definition: def, shortcutDisplay: display, isRecent: showRecent && recentSet.contains(def.id))
        }
        selectedCommandId = filteredCommands.first?.id
    }
}

/// Row item representing a single customizable shortcut in Settings → Shortcuts.
public struct ShortcutRowItem: Identifiable, Equatable, Sendable {
    public var id: String { commandId }
    public let commandId: String
    public let title: String
    public let category: String
    public let chordDisplay: String
    public let isCustom: Bool
    public let isRecording: Bool
}

/// ViewModel backing the 6-tab left-rail Settings modal with instant live-apply and auto-save.
@MainActor
public final class SettingsViewModel: ObservableObject {
    private let getSettings: () -> AppSettings
    private let mutateSettings: ((inout AppSettings) -> Void) -> Void
    private let onCadenceChanged: (Int) -> Void
    private let onAlwaysOnTopChanged: (Bool) -> Void
    private let onMinimizeToTrayChanged: (Bool) -> Void
    private let onShortcutsChanged: (ShortcutMap) -> Void
    private let onResetAllSettings: () -> Void
    private let startupService: StartupRegistrationProviding
    private let notificationService: NotificationProviding
    private let updateService: AppUpdateProviding
    private let lifecycleService: AppLifecycleProviding
    private let diagnosticsBuilder: () -> String
    private let settingsFilePath: String

    public let appVersion: String
    public var platformSummary: String {
        let v = ProcessInfo.processInfo.operatingSystemVersion
        return "macOS \(v.majorVersion).\(v.minorVersion).\(v.patchVersion) • Swift Native"
    }

    @Published public var activeTab: SettingsTabId = .general {
        didSet { cancelRecording() }
    }
    @Published public private(set) var shortcutMap: ShortcutMap
    @Published public var shortcutSearchText: String = "" {
        didSet { rebuildShortcutRows() }
    }
    @Published public private(set) var shortcutRows: [ShortcutRowItem] = []
    @Published public private(set) var recordingCommandId: String?
    @Published public private(set) var shortcutConflictWarning: String = ""
    @Published public private(set) var startupStatusMessage: String = ""
    @Published public private(set) var tileGuardMessage: String = ""

    // Updates & About
    @Published public private(set) var isCheckingUpdates: Bool = false
    @Published public private(set) var isDownloadingUpdate: Bool = false
    @Published public private(set) var downloadProgressFraction: Double = 0.0
    @Published public private(set) var updateStatusText: String = "Click Check for Updates to query GitHub Releases."
    @Published public private(set) var availableUpdate: ReleaseUpdateInfo?

    public var isRecordingShortcut: Bool { recordingCommandId != nil }
    public var canDownloadUpdate: Bool {
        guard let u = availableUpdate else { return false }
        return u.isUpdateAvailable && u.assetDownloadUrl != nil && u.checksumsDownloadUrl != nil && !isDownloadingUpdate
    }

    public init(
        appVersion: String,
        settingsFilePath: String,
        initialShortcutMap: ShortcutMap,
        startupService: StartupRegistrationProviding,
        notificationService: NotificationProviding,
        updateService: AppUpdateProviding,
        lifecycleService: AppLifecycleProviding,
        diagnosticsBuilder: @escaping () -> String,
        getSettings: @escaping () -> AppSettings,
        mutateSettings: @escaping ((inout AppSettings) -> Void) -> Void,
        onCadenceChanged: @escaping (Int) -> Void,
        onAlwaysOnTopChanged: @escaping (Bool) -> Void,
        onMinimizeToTrayChanged: @escaping (Bool) -> Void,
        onShortcutsChanged: @escaping (ShortcutMap) -> Void,
        onResetAllSettings: @escaping () -> Void
    ) {
        self.appVersion = appVersion.isEmpty ? RemoteAgentDeployer.defaultAppVersion : appVersion
        self.settingsFilePath = settingsFilePath
        self.shortcutMap = initialShortcutMap
        self.startupService = startupService
        self.notificationService = notificationService
        self.updateService = updateService
        self.lifecycleService = lifecycleService
        self.diagnosticsBuilder = diagnosticsBuilder
        self.getSettings = getSettings
        self.mutateSettings = mutateSettings
        self.onCadenceChanged = onCadenceChanged
        self.onAlwaysOnTopChanged = onAlwaysOnTopChanged
        self.onMinimizeToTrayChanged = onMinimizeToTrayChanged
        self.onShortcutsChanged = onShortcutsChanged
        self.onResetAllSettings = onResetAllSettings
        rebuildShortcutRows()
    }

    public var currentSettings: AppSettings { getSettings() }

    public func sync(shortcutMap: ShortcutMap) {
        self.shortcutMap = shortcutMap
        rebuildShortcutRows()
        objectWillChange.send()
    }

    // MARK: - General
    public func setCadence(_ ms: Int) {
        onCadenceChanged(AppSettings.normalizeSamplingIntervalMs(ms))
        objectWillChange.send()
    }

    public func setAlwaysOnTop(_ enabled: Bool) {
        onAlwaysOnTopChanged(enabled)
        objectWillChange.send()
    }

    public func setRestoreWorkspaceLayout(_ enabled: Bool) {
        mutateSettings { $0.restoreWorkspaceLayout = enabled }
        objectWillChange.send()
    }

    public func setLaunchOnStartup(_ enabled: Bool) {
        switch startupService.setEnabled(enabled) {
        case .success:
            mutateSettings { $0.launchOnStartup = enabled }
            startupStatusMessage = enabled ? "LaunchAgent installed for login startup." : "LaunchAgent removed."
        case .failure(let err):
            startupStatusMessage = "Startup error: \(err.localizedDescription)"
        }
        objectWillChange.send()
    }

    public func setMinimizeToTray(_ enabled: Bool) {
        mutateSettings { $0.minimizeToTray = enabled }
        onMinimizeToTrayChanged(enabled)
        objectWillChange.send()
    }

    public func resetAllSettings() {
        onResetAllSettings()
        objectWillChange.send()
    }

    // MARK: - Appearance
    public func setTheme(_ theme: ThemePresetId) {
        mutateSettings { $0.themeId = theme }
        objectWillChange.send()
    }

    public func setAccent(_ accent: AccentPresetId) {
        mutateSettings { $0.accentId = accent }
        objectWillChange.send()
    }

    public func setUiScale(_ scale: UiScalePreset) {
        mutateSettings { $0.uiScale = scale }
        objectWillChange.send()
    }

    public func setShowSparklineFill(_ show: Bool) {
        mutateSettings { $0.showSparklineFill = show }
        objectWillChange.send()
    }

    public func setShowHeatmapGlow(_ show: Bool) {
        mutateSettings { $0.showHeatmapGlow = show }
        objectWillChange.send()
    }

    // MARK: - Telemetry
    public func setTemperatureUnit(_ unit: TemperatureUnit) {
        mutateSettings { $0.temperatureUnit = unit }
        objectWillChange.send()
    }

    public func setNetworkUnit(_ unit: NetworkUnit) {
        mutateSettings { $0.networkUnit = unit }
        objectWillChange.send()
    }

    public func setHistoryWindow(_ seconds: Int) {
        mutateSettings { $0.historyWindowSeconds = AppSettings.normalizeHistoryWindowSeconds(seconds) }
        objectWillChange.send()
    }

    public func setCoreDisplayMode(_ mode: CoreDisplayMode) {
        mutateSettings { $0.coreDisplayMode = mode }
        objectWillChange.send()
    }

    public func setTempThresholds(warm: Double, hot: Double) {
        let pair = AppSettings.normalizeThresholdPair(
            warm: warm, hot: hot, minVal: 30, maxVal: 115,
            defaultWarm: ThermalThresholdClassifier.warmTempC,
            defaultHot: ThermalThresholdClassifier.hotTempC
        )
        mutateSettings {
            $0.warmTempC = pair.warm
            $0.hotTempC = pair.hot
        }
        objectWillChange.send()
    }

    public func setLoadThresholds(warm: Double, hot: Double) {
        let pair = AppSettings.normalizeThresholdPair(
            warm: warm, hot: hot, minVal: 10, maxVal: 100,
            defaultWarm: ThermalThresholdClassifier.warmLoadPercent,
            defaultHot: ThermalThresholdClassifier.hotLoadPercent
        )
        mutateSettings {
            $0.warmLoadPercent = pair.warm
            $0.hotLoadPercent = pair.hot
        }
        objectWillChange.send()
    }

    public func isTileVisible(_ tile: DashboardTileId) -> Bool {
        !currentSettings.hiddenTiles.contains(tile)
    }

    public func setTileVisible(_ tile: DashboardTileId, visible: Bool) {
        var nextHidden = Set(currentSettings.hiddenTiles)
        if visible {
            nextHidden.remove(tile)
            tileGuardMessage = ""
        } else {
            nextHidden.insert(tile)
            let remainingCore = AppSettings.coreNonNpuTiles.filter { !nextHidden.contains($0) }.count
            if remainingCore == 0 {
                tileGuardMessage = "At least one core dashboard tile must remain visible."
                objectWillChange.send()
                return
            }
            tileGuardMessage = ""
        }
        let normalized = AppSettings.normalizeHiddenTiles(Array(nextHidden))
        mutateSettings { $0.hiddenTiles = normalized }
        objectWillChange.send()
    }

    // MARK: - Notifications
    public func setNotificationsEnabled(_ enabled: Bool) {
        mutateSettings { $0.notificationsEnabled = enabled }
        objectWillChange.send()
    }

    public func setNotificationCooldown(_ seconds: Int) {
        mutateSettings { $0.notificationCooldownSeconds = AppSettings.normalizeNotificationCooldownSeconds(seconds) }
        objectWillChange.send()
    }

    public func setNotifyOnThermalAlert(_ enabled: Bool) {
        mutateSettings { $0.notifyOnThermalAlert = enabled }
        objectWillChange.send()
    }

    public func setThermalAlertTempC(_ tempC: Double) {
        mutateSettings { $0.thermalAlertTempC = AppSettings.normalizeThermalAlertTempC(tempC) }
        objectWillChange.send()
    }

    public func setNotifyOnRemoteDisconnect(_ enabled: Bool) {
        mutateSettings { $0.notifyOnRemoteDisconnect = enabled }
        objectWillChange.send()
    }

    public func setNotifyOnAppUpdate(_ enabled: Bool) {
        mutateSettings { $0.notifyOnAppUpdate = enabled }
        objectWillChange.send()
    }

    public func sendTestNotification() {
        notificationService.send(AppNotification(
            category: .test,
            title: "Tessel Notifications Active",
            body: "OS-native notifications are working on this Mac.",
            targetKey: "test"
        ))
    }

    // MARK: - Shortcuts
    public func beginRecording(_ commandId: String) {
        guard CommandPaletteEngine.isKnownCommand(commandId) else { return }
        recordingCommandId = commandId
        shortcutConflictWarning = ""
        rebuildShortcutRows()
    }

    public func cancelRecording() {
        guard recordingCommandId != nil else { return }
        recordingCommandId = nil
        rebuildShortcutRows()
    }

    @discardableResult
    public func tryApplyRecordedChord(_ chord: ShortcutChord) -> Bool {
        guard let targetId = recordingCommandId else { return false }
        if let conflictId = shortcutMap.findConflict(for: targetId, chord: chord) {
            let title = CommandPaletteEngine.command(for: conflictId)?.title ?? conflictId
            shortcutConflictWarning = "Shortcut \(chord.formatForMacOS()) is already assigned to \"\(title)\"."
            return false
        }

        shortcutMap = shortcutMap.withBinding(commandId: targetId, chord: chord)
        let exported = shortcutMap.exportOverrides()
        recordingCommandId = nil
        shortcutConflictWarning = ""
        mutateSettings { $0.customShortcuts = exported }
        onShortcutsChanged(shortcutMap)
        rebuildShortcutRows()
        return true
    }

    public func unbindCommand(_ commandId: String) {
        guard CommandPaletteEngine.isKnownCommand(commandId) else { return }
        shortcutMap = shortcutMap.withBinding(commandId: commandId, chord: .empty)
        if recordingCommandId == commandId { recordingCommandId = nil }
        shortcutConflictWarning = ""
        let exported = shortcutMap.exportOverrides()
        mutateSettings { $0.customShortcuts = exported }
        onShortcutsChanged(shortcutMap)
        rebuildShortcutRows()
    }

    public func resetShortcut(_ commandId: String) {
        guard let cmd = CommandPaletteEngine.command(for: commandId) else { return }
        let defChord = ShortcutChord.parse(cmd.defaultShortcut) ?? .empty
        if shortcutMap.findConflict(for: commandId, chord: defChord) != nil {
            shortcutConflictWarning = "Cannot reset: default \(defChord.formatForMacOS()) is bound to another command."
            return
        }
        shortcutMap = shortcutMap.resetting(commandId: commandId)
        shortcutConflictWarning = ""
        let exported = shortcutMap.exportOverrides()
        mutateSettings { $0.customShortcuts = exported }
        onShortcutsChanged(shortcutMap)
        rebuildShortcutRows()
    }

    public func resetAllShortcuts() {
        shortcutMap = .createDefaults()
        recordingCommandId = nil
        shortcutConflictWarning = ""
        mutateSettings { $0.customShortcuts = [:] }
        onShortcutsChanged(shortcutMap)
        rebuildShortcutRows()
    }

    // MARK: - Updates & About
    public func setAutoCheckUpdates(_ enabled: Bool) {
        mutateSettings { $0.autoCheckUpdates = enabled }
        objectWillChange.send()
    }

    public func setIncludePrereleases(_ enabled: Bool) {
        mutateSettings { $0.includePrereleases = enabled }
        objectWillChange.send()
    }

    @discardableResult
    public func checkForUpdates() async -> ReleaseUpdateInfo? {
        guard !isCheckingUpdates else { return availableUpdate }
        isCheckingUpdates = true
        updateStatusText = "Checking GitHub Releases…"
        defer { isCheckingUpdates = false }

        do {
            let info = try await updateService.checkForUpdates(
                currentVersion: appVersion,
                includePrereleases: currentSettings.includePrereleases
            )
            availableUpdate = info
            updateStatusText = info.isUpdateAvailable
                ? "Update available: \(info.tagName) (current v\(info.currentVersion))."
                : "You are up to date (v\(info.currentVersion))."
            return info
        } catch {
            updateStatusText = "Update check failed: \(error.localizedDescription)"
            return nil
        }
    }

    @discardableResult
    public func downloadAndInstallUpdate() async -> UpdateInstallResult? {
        guard let info = availableUpdate, info.isUpdateAvailable, !isDownloadingUpdate else { return nil }
        isDownloadingUpdate = true
        downloadProgressFraction = 0.0
        defer { isDownloadingUpdate = false }

        let result = await updateService.downloadVerifyAndLaunch(updateInfo: info) { [weak self] prog in
            Task { @MainActor [weak self] in
                self?.updateStatusText = prog.stage
                self?.downloadProgressFraction = prog.fraction
            }
        }
        updateStatusText = result.message
        return result
    }

    public func openReleasePage() {
        let url = availableUpdate?.releasePageUrl ?? "https://github.com/\(ReleaseUpdateEvaluator.defaultRepository)/releases"
        lifecycleService.openUrlInBrowser(url)
    }

    public func restartApp() { lifecycleService.restartApplication() }
    public func openSettingsFolder() { lifecycleService.openFolderInFileManager(path: settingsFilePath) }
    public func copyDiagnostics() { lifecycleService.copyTextToClipboard(diagnosticsBuilder()) }

    private func rebuildShortcutRows() {
        let filter = shortcutSearchText.trimmingCharacters(in: .whitespacesAndNewlines).lowercased()
        var rows: [ShortcutRowItem] = []
        for cmd in CommandPaletteEngine.catalog where cmd.allowShortcut {
            if !filter.isEmpty &&
                !cmd.title.lowercased().contains(filter) &&
                !cmd.category.lowercased().contains(filter) &&
                !cmd.keywords.lowercased().contains(filter) {
                continue
            }
            let active = shortcutMap.chord(for: cmd.id)
            let def = ShortcutChord.parse(cmd.defaultShortcut) ?? .empty
            rows.append(ShortcutRowItem(
                commandId: cmd.id,
                title: cmd.title,
                category: cmd.category,
                chordDisplay: active.isEmpty ? "Unbound" : active.formatForMacOS(),
                isCustom: active != def,
                isRecording: recordingCommandId == cmd.id
            ))
        }
        shortcutRows = rows
    }
}
