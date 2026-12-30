import SwiftUI
import TesselCore

/// Modern Obsidian pill toggle switch style synchronized with `shared/design-tokens.json` (`controls.toggleSwitch`).
public struct ObsidianToggleSwitchStyle: ToggleStyle {
    public init() {}

    public func makeBody(configuration: Configuration) -> some View {
        ObsidianToggleSwitchRowBody(configuration: configuration)
    }
}

private struct ObsidianToggleSwitchRowBody: View {
    let configuration: ToggleStyleConfiguration
    @ObservedObject private var theme = ThemeManager.shared
    @State private var isHovered = false

    private var trackWidth: CGFloat { CGFloat(ObsidianDesignTokens.toggleSwitchTrackWidth) }
    private var trackHeight: CGFloat { CGFloat(ObsidianDesignTokens.toggleSwitchTrackHeight) }
    private var trackRadius: CGFloat { CGFloat(ObsidianDesignTokens.toggleSwitchTrackCornerRadius) }
    private var thumbDiameter: CGFloat { CGFloat(ObsidianDesignTokens.toggleSwitchThumbDiameter) }
    private var thumbInset: CGFloat { CGFloat(ObsidianDesignTokens.toggleSwitchThumbInset) }
    private var rowRadius: CGFloat { CGFloat(ObsidianDesignTokens.settingsRowCornerRadius) }

    var body: some View {
        let _ = theme.revision
        let isOn = configuration.isOn
        let travel = trackWidth - 2.0 - (thumbInset * 2.0) - thumbDiameter

        Button(action: {
            withAnimation(.easeOut(duration: 0.14)) {
                configuration.isOn.toggle()
            }
        }) {
            HStack(spacing: 14) {
                configuration.label
                    .frame(maxWidth: .infinity, alignment: .leading)

                ZStack(alignment: .leading) {
                    RoundedRectangle(cornerRadius: trackRadius, style: .continuous)
                        .fill(isOn ? ObsidianTheme.severityNominal : ObsidianTheme.canvas)
                        .overlay(
                            RoundedRectangle(cornerRadius: trackRadius, style: .continuous)
                                .stroke(isOn ? ObsidianTheme.severityNominal : ObsidianTheme.activeBorder, lineWidth: 1)
                        )
                        .frame(width: trackWidth, height: trackHeight)

                    Circle()
                        .fill(isOn ? ObsidianTheme.cardSurface : (isHovered ? ObsidianTheme.secondaryText : ObsidianTheme.mutedText))
                        .frame(width: thumbDiameter, height: thumbDiameter)
                        .offset(x: 1.0 + thumbInset + (isOn ? travel : 0.0))
                }
                .animation(.easeOut(duration: 0.14), value: isOn)
            }
            .padding(.horizontal, 12)
            .padding(.vertical, 9)
            .background(isHovered ? ObsidianTheme.elevatedSurface : Color.clear)
            .clipShape(RoundedRectangle(cornerRadius: rowRadius, style: .continuous))
            .contentShape(Rectangle())
        }
        .buttonStyle(.plain)
        .onHover { hovering in isHovered = hovering }
    }
}

/// Modern Obsidian selectable toggle chip style synchronized with `shared/design-tokens.json` (`controls.toggleChip`).
public struct ObsidianToggleChipStyle: ToggleStyle {
    public init() {}

    public func makeBody(configuration: Configuration) -> some View {
        ObsidianToggleChipBody(configuration: configuration)
    }
}

private struct ObsidianToggleChipBody: View {
    let configuration: ToggleStyleConfiguration
    @ObservedObject private var theme = ThemeManager.shared
    @State private var isHovered = false

    private var cornerRadius: CGFloat { CGFloat(ObsidianDesignTokens.toggleChipCornerRadius) }
    private var dotDiameter: CGFloat { CGFloat(ObsidianDesignTokens.toggleChipIndicatorDiameter) }

    var body: some View {
        let _ = theme.revision
        let isOn = configuration.isOn

        Button(action: { configuration.isOn.toggle() }) {
            HStack(spacing: 6) {
                Circle()
                    .fill(isOn ? ObsidianTheme.severityNominal : ObsidianTheme.activeBorder)
                    .frame(width: dotDiameter, height: dotDiameter)

                configuration.label
                    .font(ObsidianTheme.uiFont(size: 11.5, weight: isOn ? .medium : .regular))
                    .foregroundColor(isOn || isHovered ? ObsidianTheme.primaryText : ObsidianTheme.mutedText)
            }
            .padding(.horizontal, 10)
            .padding(.vertical, 6)
            .background(isOn ? ObsidianTheme.nominalFill : (isHovered ? ObsidianTheme.elevatedSurface : ObsidianTheme.secondarySurface))
            .clipShape(RoundedRectangle(cornerRadius: cornerRadius, style: .continuous))
            .overlay(
                RoundedRectangle(cornerRadius: cornerRadius, style: .continuous)
                    .stroke(isOn ? ObsidianTheme.severityNominal : (isHovered ? ObsidianTheme.activeBorder : ObsidianTheme.hairlineBorder), lineWidth: 1)
            )
            .contentShape(Rectangle())
        }
        .buttonStyle(.plain)
        .onHover { hovering in isHovered = hovering }
    }
}

/// Six-tab left-rail Settings modal (`⌘,`) with instant live-apply and auto-save mirroring Windows `SettingsModal.xaml`.
public struct SettingsModal: View {
    @ObservedObject public var viewModel: SettingsViewModel
    public let onClose: () -> Void

    public init(viewModel: SettingsViewModel, onClose: @escaping () -> Void) {
        self.viewModel = viewModel
        self.onClose = onClose
    }

    public var body: some View {
        ZStack {
            ObsidianTheme.modalScrim
                .ignoresSafeArea()
                .onTapGesture { onClose() }

            VStack(spacing: 0) {
                // Header
                HStack {
                    Text("Settings")
                        .font(ObsidianTheme.uiFont(size: 14, weight: .semibold))
                        .foregroundColor(ObsidianTheme.primaryText)
                    Text("Changes apply and save automatically")
                        .font(ObsidianTheme.uiFont(size: 11))
                        .foregroundColor(ObsidianTheme.mutedText)
                    Spacer()
                    Button(action: onClose) {
                        Text("✕")
                            .font(ObsidianTheme.monoFont(size: 11, weight: .semibold))
                            .foregroundColor(ObsidianTheme.secondaryText)
                            .frame(width: 24, height: 22)
                            .background(ObsidianTheme.cardSurface)
                            .clipShape(RoundedRectangle(cornerRadius: 4, style: .continuous))
                    }
                    .buttonStyle(.plain)
                    .help("Close Settings (Esc)")
                }
                .padding(.horizontal, 14)
                .padding(.vertical, 10)
                .background(ObsidianTheme.secondarySurface)

                Rectangle().fill(ObsidianTheme.hairlineBorder).frame(height: 1)

                // Body: 6 Vertical Tabs on Left + Scrollable Content on Right
                HStack(spacing: 0) {
                    VStack(alignment: .leading, spacing: 3) {
                        navTab(.general, "General")
                        navTab(.appearance, "Appearance")
                        navTab(.telemetry, "Telemetry")
                        navTab(.notifications, "Notifications")
                        navTab(.shortcuts, "Shortcuts")
                        navTab(.updatesAbout, "Updates & About")
                        Spacer()
                    }
                    .padding(8)
                    .frame(width: 165)
                    .background(ObsidianTheme.canvas)

                    Rectangle().fill(ObsidianTheme.hairlineBorder).frame(width: 1)

                    ScrollView {
                        VStack(alignment: .leading, spacing: 12) {
                            switch viewModel.activeTab {
                            case .general: generalTab
                            case .appearance: appearanceTab
                            case .telemetry: telemetryTab
                            case .notifications: notificationsTab
                            case .shortcuts: shortcutsTab
                            case .updatesAbout: updatesAboutTab
                            }
                        }
                        .padding(16)
                        .frame(maxWidth: .infinity, alignment: .leading)
                    }
                }
            }
            .frame(maxWidth: 780, maxHeight: 580)
            .background(ObsidianTheme.cardSurface)
            .clipShape(RoundedRectangle(cornerRadius: 8, style: .continuous))
            .overlay(
                RoundedRectangle(cornerRadius: 8, style: .continuous)
                    .stroke(ObsidianTheme.activeBorder, lineWidth: 1)
            )
            .padding(20)
        }
    }

    private func navTab(_ tab: SettingsTabId, _ label: String) -> some View {
        let active = viewModel.activeTab == tab
        return Button(action: { viewModel.activeTab = tab }) {
            HStack {
                Text(label)
                    .font(ObsidianTheme.uiFont(size: 12, weight: active ? .semibold : .regular))
                    .foregroundColor(active ? ObsidianTheme.severityNominal : ObsidianTheme.secondaryText)
                Spacer()
            }
            .padding(.horizontal, 10)
            .padding(.vertical, 7)
            .background(active ? ObsidianTheme.secondarySurface : Color.clear)
            .clipShape(RoundedRectangle(cornerRadius: 5, style: .continuous))
            .overlay(
                RoundedRectangle(cornerRadius: 5, style: .continuous)
                    .stroke(active ? ObsidianTheme.severityNominal : Color.clear, lineWidth: 1)
            )
        }
        .buttonStyle(.plain)
    }

    private func sectionLabel(_ title: String) -> some View {
        Text(title)
            .font(ObsidianTheme.uiFont(size: 10.5, weight: .semibold))
            .foregroundColor(ObsidianTheme.mutedText)
            .padding(.top, 4)
    }

    private func optionPill(_ title: String, active: Bool, action: @escaping () -> Void) -> some View {
        Button(action: action) {
            Text(title)
                .font(ObsidianTheme.uiFont(size: 11.5, weight: active ? .semibold : .regular))
                .foregroundColor(active ? ObsidianTheme.severityNominal : ObsidianTheme.secondaryText)
                .padding(.horizontal, 10)
                .padding(.vertical, 5)
                .background(ObsidianTheme.secondarySurface)
                .clipShape(RoundedRectangle(cornerRadius: 4, style: .continuous))
                .overlay(
                    RoundedRectangle(cornerRadius: 4, style: .continuous)
                        .stroke(active ? ObsidianTheme.severityNominal : ObsidianTheme.hairlineBorder, lineWidth: 1)
                )
        }
        .buttonStyle(.plain)
    }

    private func settingsGroup<Content: View>(@ViewBuilder content: () -> Content) -> some View {
        let radius = CGFloat(ObsidianDesignTokens.settingsGroupCornerRadius)
        return VStack(alignment: .leading, spacing: 0) {
            content()
        }
        .background(ObsidianTheme.secondarySurface)
        .clipShape(RoundedRectangle(cornerRadius: radius, style: .continuous))
        .overlay(
            RoundedRectangle(cornerRadius: radius, style: .continuous)
                .stroke(ObsidianTheme.hairlineBorder, lineWidth: 1)
        )
    }

    private var settingsDivider: some View {
        Rectangle()
            .fill(ObsidianTheme.hairlineBorder)
            .frame(height: 1)
            .padding(.horizontal, 12)
    }

    private func switchRow(_ title: String, subtitle: String, isOn: Binding<Bool>) -> some View {
        Toggle(isOn: isOn) {
            VStack(alignment: .leading, spacing: 1) {
                Text(title)
                    .font(ObsidianTheme.uiFont(size: 12, weight: .medium))
                    .foregroundColor(ObsidianTheme.primaryText)
                Text(subtitle)
                    .font(ObsidianTheme.uiFont(size: 11))
                    .foregroundColor(ObsidianTheme.mutedText)
            }
        }
        .toggleStyle(ObsidianToggleSwitchStyle())
    }

    // MARK: - 1. General
    private var generalTab: some View {
        let s = viewModel.currentSettings
        return VStack(alignment: .leading, spacing: 10) {
            Text("General")
                .font(ObsidianTheme.uiFont(size: 14, weight: .semibold))
                .foregroundColor(ObsidianTheme.primaryText)

            sectionLabel("SAMPLING CADENCE")
            HStack(spacing: 6) {
                optionPill("0.5s (Fast)", active: s.samplingIntervalMs == 500) { viewModel.setCadence(500) }
                optionPill("1s (Default)", active: s.samplingIntervalMs == 1000) { viewModel.setCadence(1000) }
                optionPill("2s (Slow)", active: s.samplingIntervalMs == 2000) { viewModel.setCadence(2000) }
            }

            sectionLabel("WINDOW & LIFECYCLE")
            settingsGroup {
                switchRow("Always on Top", subtitle: "Float window above other applications", isOn: Binding(
                    get: { viewModel.currentSettings.alwaysOnTop },
                    set: { viewModel.setAlwaysOnTop($0) }
                ))
                settingsDivider
                switchRow("Restore workspace layout on launch", subtitle: "Reopen multi-pane splits and remote tabs automatically", isOn: Binding(
                    get: { viewModel.currentSettings.restoreWorkspaceLayout },
                    set: { viewModel.setRestoreWorkspaceLayout($0) }
                ))
                settingsDivider
                switchRow("Launch Tessel on system startup", subtitle: "Register a macOS LaunchAgent on login", isOn: Binding(
                    get: { viewModel.currentSettings.launchOnStartup },
                    set: { viewModel.setLaunchOnStartup($0) }
                ))
                if !viewModel.startupStatusMessage.isEmpty {
                    Text(viewModel.startupStatusMessage)
                        .font(ObsidianTheme.uiFont(size: 11))
                        .foregroundColor(ObsidianTheme.mutedText)
                        .frame(maxWidth: .infinity, alignment: .leading)
                        .padding(.horizontal, 12)
                        .padding(.bottom, 8)
                }
                settingsDivider
                switchRow("Minimize to Menu Bar", subtitle: "Clicking Close hides to Menu Bar; quit via Menu", isOn: Binding(
                    get: { viewModel.currentSettings.minimizeToTray },
                    set: { viewModel.setMinimizeToTray($0) }
                ))
            }

            sectionLabel("RESET")
            Button(action: { viewModel.resetAllSettings() }) {
                Text("Reset All Settings to Defaults")
                    .font(ObsidianTheme.uiFont(size: 11.5, weight: .medium))
                    .foregroundColor(ObsidianTheme.severityHot)
                    .padding(.horizontal, 10)
                    .padding(.vertical, 5)
                    .background(ObsidianTheme.secondarySurface)
                    .clipShape(RoundedRectangle(cornerRadius: 4, style: .continuous))
                    .overlay(
                        RoundedRectangle(cornerRadius: 4, style: .continuous)
                            .stroke(ObsidianTheme.severityHot, lineWidth: 1)
                    )
            }
            .buttonStyle(.plain)
        }
        .foregroundColor(ObsidianTheme.primaryText)
        .font(ObsidianTheme.uiFont(size: 12))
    }

    // MARK: - 2. Appearance
    private var appearanceTab: some View {
        let s = viewModel.currentSettings
        return VStack(alignment: .leading, spacing: 10) {
            Text("Appearance")
                .font(ObsidianTheme.uiFont(size: 14, weight: .semibold))
                .foregroundColor(ObsidianTheme.primaryText)

            sectionLabel("THEME PRESET")
            HStack(spacing: 6) {
                ForEach(ThemeCatalog.themes) { t in
                    optionPill(t.displayName, active: s.themeId == t.id) { viewModel.setTheme(t.id) }
                }
            }

            sectionLabel("ACCENT COLOR")
            HStack(spacing: 6) {
                ForEach(ThemeCatalog.accents) { a in
                    optionPill(a.displayName, active: s.accentId == a.id) { viewModel.setAccent(a.id) }
                }
            }

            sectionLabel("UI SCALE / DENSITY")
            HStack(spacing: 6) {
                optionPill("Compact (90%)", active: s.uiScale == .compact) { viewModel.setUiScale(.compact) }
                optionPill("Standard (100%)", active: s.uiScale == .standard) { viewModel.setUiScale(.standard) }
                optionPill("Comfortable (110%)", active: s.uiScale == .comfortable) { viewModel.setUiScale(.comfortable) }
            }

            sectionLabel("VISUAL EFFECTS")
            settingsGroup {
                switchRow("Translucent sparkline area fill", subtitle: "Shade the region beneath telemetry history curves", isOn: Binding(
                    get: { viewModel.currentSettings.showSparklineFill },
                    set: { viewModel.setShowSparklineFill($0) }
                ))
                settingsDivider
                switchRow("Silicon Die peak luminance glow", subtitle: "Highlight hot CPU cores with a luminous edge aura", isOn: Binding(
                    get: { viewModel.currentSettings.showHeatmapGlow },
                    set: { viewModel.setShowHeatmapGlow($0) }
                ))
            }
        }
        .foregroundColor(ObsidianTheme.primaryText)
        .font(ObsidianTheme.uiFont(size: 12))
    }

    // MARK: - 3. Telemetry
    private var telemetryTab: some View {
        let s = viewModel.currentSettings
        return VStack(alignment: .leading, spacing: 10) {
            Text("Telemetry & Units")
                .font(ObsidianTheme.uiFont(size: 14, weight: .semibold))
                .foregroundColor(ObsidianTheme.primaryText)

            sectionLabel("TEMPERATURE UNIT")
            HStack(spacing: 6) {
                optionPill("Celsius (°C)", active: s.temperatureUnit == .celsius) { viewModel.setTemperatureUnit(.celsius) }
                optionPill("Fahrenheit (°F)", active: s.temperatureUnit == .fahrenheit) { viewModel.setTemperatureUnit(.fahrenheit) }
            }

            sectionLabel("NETWORK THROUGHPUT UNIT")
            HStack(spacing: 6) {
                optionPill("Bits/sec (Mbps)", active: s.networkUnit == .bitsPerSecond) { viewModel.setNetworkUnit(.bitsPerSecond) }
                optionPill("Bytes/sec (MB/s)", active: s.networkUnit == .bytesPerSecond) { viewModel.setNetworkUnit(.bytesPerSecond) }
            }

            sectionLabel("SPARKLINE HISTORY WINDOW")
            HStack(spacing: 6) {
                ForEach(AppSettings.supportedHistoryWindowsSeconds, id: \.self) { sec in
                    optionPill("\(sec)s", active: s.historyWindowSeconds == sec) { viewModel.setHistoryWindow(sec) }
                }
            }

            sectionLabel("CPU CORE MATRIX DEFAULT")
            HStack(spacing: 6) {
                optionPill("Physical Cores", active: s.coreDisplayMode == .physical) { viewModel.setCoreDisplayMode(.physical) }
                optionPill("Logical Threads", active: s.coreDisplayMode == .logical) { viewModel.setCoreDisplayMode(.logical) }
            }

            sectionLabel("SEVERITY THRESHOLDS (WARM / HOT)")
            HStack(spacing: 12) {
                Stepper("Temp Warm: \(Int(s.warmTempC))°C", value: Binding(
                    get: { viewModel.currentSettings.warmTempC },
                    set: { viewModel.setTempThresholds(warm: $0, hot: viewModel.currentSettings.hotTempC) }
                ), in: 30...110, step: 5)
                Stepper("Temp Hot: \(Int(s.hotTempC))°C", value: Binding(
                    get: { viewModel.currentSettings.hotTempC },
                    set: { viewModel.setTempThresholds(warm: viewModel.currentSettings.warmTempC, hot: $0) }
                ), in: 35...115, step: 5)
            }
            HStack(spacing: 12) {
                Stepper("Load Warm: \(Int(s.warmLoadPercent))%", value: Binding(
                    get: { viewModel.currentSettings.warmLoadPercent },
                    set: { viewModel.setLoadThresholds(warm: $0, hot: viewModel.currentSettings.hotLoadPercent) }
                ), in: 10...95, step: 5)
                Stepper("Load Hot: \(Int(s.hotLoadPercent))%", value: Binding(
                    get: { viewModel.currentSettings.hotLoadPercent },
                    set: { viewModel.setLoadThresholds(warm: viewModel.currentSettings.warmLoadPercent, hot: $0) }
                ), in: 15...100, step: 5)
            }

            sectionLabel("VISIBLE DASHBOARD TILES (GLOBAL)")
            VStack(alignment: .leading, spacing: 6) {
                HStack(spacing: 6) {
                    tileToggle(.cpu, "CPU")
                    tileToggle(.gpu, "GPU")
                    tileToggle(.memory, "Memory")
                    tileToggle(.thermalsPower, "Thermals & Power")
                }
                HStack(spacing: 6) {
                    tileToggle(.storage, "Storage")
                    tileToggle(.network, "Network")
                    tileToggle(.npu, "NPU / AI (when present)")
                }
            }
            if !viewModel.tileGuardMessage.isEmpty {
                Text(viewModel.tileGuardMessage)
                    .font(ObsidianTheme.uiFont(size: 11))
                    .foregroundColor(ObsidianTheme.severityWarm)
            }
        }
        .foregroundColor(ObsidianTheme.primaryText)
        .font(ObsidianTheme.uiFont(size: 12))
    }

    private func tileToggle(_ tile: DashboardTileId, _ title: String) -> some View {
        Toggle(title, isOn: Binding(
            get: { viewModel.isTileVisible(tile) },
            set: { viewModel.setTileVisible(tile, visible: $0) }
        ))
        .toggleStyle(ObsidianToggleChipStyle())
    }

    // MARK: - 4. Notifications
    private var notificationsTab: some View {
        let s = viewModel.currentSettings
        return VStack(alignment: .leading, spacing: 10) {
            Text("OS-Native Notifications")
                .font(ObsidianTheme.uiFont(size: 14, weight: .semibold))
                .foregroundColor(ObsidianTheme.primaryText)
            Text("Alerts are delivered via macOS Notification Center so your telemetry grid stays uncluttered.")
                .font(ObsidianTheme.uiFont(size: 11.5))
                .foregroundColor(ObsidianTheme.mutedText)

            settingsGroup {
                switchRow("Enable OS-native notifications", subtitle: "Master switch for desktop alert delivery", isOn: Binding(
                    get: { viewModel.currentSettings.notificationsEnabled },
                    set: { viewModel.setNotificationsEnabled($0) }
                ))
            }

            sectionLabel("ALERT TRIGGERS")
            settingsGroup {
                switchRow("Thermal threshold alert", subtitle: "Notify when CPU or GPU temperature reaches the threshold below", isOn: Binding(
                    get: { viewModel.currentSettings.notifyOnThermalAlert },
                    set: { viewModel.setNotifyOnThermalAlert($0) }
                ))
                Stepper("Thermal alert threshold: \(Int(s.thermalAlertTempC))°C", value: Binding(
                    get: { viewModel.currentSettings.thermalAlertTempC },
                    set: { viewModel.setThermalAlertTempC($0) }
                ), in: 40...115, step: 5)
                .font(ObsidianTheme.uiFont(size: 11.5))
                .foregroundColor(ObsidianTheme.secondaryText)
                .frame(maxWidth: .infinity, alignment: .leading)
                .padding(.horizontal, 12)
                .padding(.bottom, 9)
                settingsDivider
                switchRow("Remote device disconnect", subtitle: "Notify when a connected remote agent drops offline", isOn: Binding(
                    get: { viewModel.currentSettings.notifyOnRemoteDisconnect },
                    set: { viewModel.setNotifyOnRemoteDisconnect($0) }
                ))
                settingsDivider
                switchRow("App update available", subtitle: "Notify when a newer verified Tessel release is found", isOn: Binding(
                    get: { viewModel.currentSettings.notifyOnAppUpdate },
                    set: { viewModel.setNotifyOnAppUpdate($0) }
                ))
            }

            sectionLabel("COOLDOWN")
            Stepper("Cooldown between repeated alerts: \(s.notificationCooldownSeconds)s", value: Binding(
                get: { viewModel.currentSettings.notificationCooldownSeconds },
                set: { viewModel.setNotificationCooldown($0) }
            ), in: 10...3600, step: 15)

            optionPill("Send Test Notification", active: false) { viewModel.sendTestNotification() }
        }
        .foregroundColor(ObsidianTheme.primaryText)
        .font(ObsidianTheme.uiFont(size: 12))
    }

    // MARK: - 5. Shortcuts
    private var shortcutsTab: some View {
        VStack(alignment: .leading, spacing: 8) {
            HStack {
                Text("Keyboard Shortcuts")
                    .font(ObsidianTheme.uiFont(size: 14, weight: .semibold))
                    .foregroundColor(ObsidianTheme.primaryText)
                Spacer()
                optionPill("Reset All Defaults", active: false) { viewModel.resetAllShortcuts() }
            }

            TextField("Filter shortcuts…", text: $viewModel.shortcutSearchText)
                .textFieldStyle(.plain)
                .padding(.horizontal, 8)
                .padding(.vertical, 5)
                .background(ObsidianTheme.secondarySurface)
                .clipShape(RoundedRectangle(cornerRadius: 4, style: .continuous))
                .overlay(RoundedRectangle(cornerRadius: 4, style: .continuous).stroke(ObsidianTheme.hairlineBorder, lineWidth: 1))

            Text("Click any shortcut to record a new keybinding. Press Esc to cancel, or Delete to unbind.")
                .font(ObsidianTheme.uiFont(size: 11))
                .foregroundColor(ObsidianTheme.mutedText)

            if !viewModel.shortcutConflictWarning.isEmpty {
                Text(viewModel.shortcutConflictWarning)
                    .font(ObsidianTheme.uiFont(size: 11.5))
                    .foregroundColor(ObsidianTheme.severityHot)
                    .padding(6)
                    .background(ObsidianTheme.hotFill)
                    .clipShape(RoundedRectangle(cornerRadius: 4, style: .continuous))
            }

            ForEach(viewModel.shortcutRows) { row in
                HStack {
                    VStack(alignment: .leading, spacing: 1) {
                        Text(row.title)
                            .font(ObsidianTheme.uiFont(size: 12))
                            .foregroundColor(ObsidianTheme.primaryText)
                        Text(row.category)
                            .font(ObsidianTheme.uiFont(size: 10))
                            .foregroundColor(ObsidianTheme.mutedText)
                    }
                    Spacer()
                    Button(action: { viewModel.beginRecording(row.commandId) }) {
                        Text(row.isRecording ? "Press keys…" : row.chordDisplay)
                            .font(ObsidianTheme.monoFont(size: 10.5, weight: .semibold))
                            .foregroundColor(ObsidianTheme.severityNominal)
                            .padding(.horizontal, 8)
                            .padding(.vertical, 3)
                            .background(row.isRecording ? ObsidianTheme.nominalFill : ObsidianTheme.secondarySurface)
                            .clipShape(RoundedRectangle(cornerRadius: 4, style: .continuous))
                            .overlay(
                                RoundedRectangle(cornerRadius: 4, style: .continuous)
                                    .stroke(row.isRecording ? ObsidianTheme.severityNominal : ObsidianTheme.hairlineBorder, lineWidth: 1)
                            )
                    }
                    .buttonStyle(.plain)

                    if row.isCustom {
                        Button(action: { viewModel.resetShortcut(row.commandId) }) {
                            Text("↺")
                                .font(ObsidianTheme.monoFont(size: 11))
                                .foregroundColor(ObsidianTheme.secondaryText)
                                .padding(.horizontal, 5)
                                .padding(.vertical, 3)
                                .background(ObsidianTheme.secondarySurface)
                                .clipShape(RoundedRectangle(cornerRadius: 4, style: .continuous))
                        }
                        .buttonStyle(.plain)
                        .help("Reset shortcut to default")
                    }
                }
                .padding(.vertical, 4)
                Rectangle().fill(ObsidianTheme.hairlineBorder).frame(height: 1)
            }
        }
        .foregroundColor(ObsidianTheme.primaryText)
    }

    // MARK: - 6. Updates & About
    private var updatesAboutTab: some View {
        VStack(alignment: .leading, spacing: 10) {
            Text("Updates & About")
                .font(ObsidianTheme.uiFont(size: 14, weight: .semibold))
                .foregroundColor(ObsidianTheme.primaryText)

            VStack(alignment: .leading, spacing: 2) {
                Text("TESSEL v\(viewModel.appVersion)")
                    .font(ObsidianTheme.monoFont(size: 13, weight: .semibold))
                    .foregroundColor(ObsidianTheme.primaryText)
                Text(viewModel.platformSummary)
                    .font(ObsidianTheme.uiFont(size: 11))
                    .foregroundColor(ObsidianTheme.mutedText)
            }
            .padding(10)
            .frame(maxWidth: .infinity, alignment: .leading)
            .background(ObsidianTheme.secondarySurface)
            .clipShape(RoundedRectangle(cornerRadius: 6, style: .continuous))

            settingsGroup {
                switchRow("Check for updates on launch", subtitle: "Query GitHub Releases in the background when Tessel starts", isOn: Binding(
                    get: { viewModel.currentSettings.autoCheckUpdates },
                    set: { viewModel.setAutoCheckUpdates($0) }
                ))
                settingsDivider
                switchRow("Include prerelease builds", subtitle: "Opt in to beta and release-candidate builds", isOn: Binding(
                    get: { viewModel.currentSettings.includePrereleases },
                    set: { viewModel.setIncludePrereleases($0) }
                ))
            }

            Text(viewModel.updateStatusText)
                .font(ObsidianTheme.uiFont(size: 11.5))
                .foregroundColor(ObsidianTheme.secondaryText)

            if viewModel.isDownloadingUpdate {
                ProgressView(value: viewModel.downloadProgressFraction)
                    .progressViewStyle(.linear)
            }

            HStack(spacing: 8) {
                optionPill(viewModel.isCheckingUpdates ? "Checking…" : "Check for Updates", active: false) {
                    Task { await viewModel.checkForUpdates() }
                }
                if viewModel.canDownloadUpdate {
                    optionPill("Download, Verify SHA-256 & Open DMG", active: true) {
                        Task { await viewModel.downloadAndInstallUpdate() }
                    }
                }
                optionPill("Open GitHub Releases", active: false) { viewModel.openReleasePage() }
            }

            if let notes = viewModel.availableUpdate?.releaseNotes, !notes.isEmpty {
                ScrollView {
                    Text(notes)
                        .font(ObsidianTheme.monoFont(size: 10.5))
                        .foregroundColor(ObsidianTheme.secondaryText)
                        .frame(maxWidth: .infinity, alignment: .leading)
                }
                .frame(maxHeight: 110)
                .padding(8)
                .background(ObsidianTheme.canvas)
                .clipShape(RoundedRectangle(cornerRadius: 5, style: .continuous))
            }

            sectionLabel("MAINTENANCE & DIAGNOSTICS")
            HStack(spacing: 8) {
                optionPill("Restart Tessel", active: false) { viewModel.restartApp() }
                optionPill("Open Settings Folder", active: false) { viewModel.openSettingsFolder() }
                optionPill("Copy Diagnostics", active: false) { viewModel.copyDiagnostics() }
            }
        }
        .foregroundColor(ObsidianTheme.primaryText)
        .font(ObsidianTheme.uiFont(size: 12))
    }
}
