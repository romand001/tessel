import AppKit
import SwiftUI
import TesselCore

/// Root macOS window with slim 32pt minimalist titlebar featuring a pressable top-left `TESSEL`
/// dropdown menu button (after native traffic lights), single-local-pane visual invariance OR
/// binary split-tree multi-pane workspace, `⌘⇧P` Command Palette, `⌘,` 6-tab Settings modal,
/// Close-to-Menu-Bar lifecycle, and customizable `NSEvent` shortcut routing.
public struct MainWindowView: View {
    @ObservedObject public var workspace: WorkspaceViewModel
    @ObservedObject public var localDashboard: DashboardViewModel
    @ObservedObject private var themeManager = ThemeManager.shared
    private let onFirstFrameReady: (@MainActor () -> Void)?
    @State private var didNotifyFirstFrame: Bool = false

    public init(workspace: WorkspaceViewModel, onFirstFrameReady: (@MainActor () -> Void)? = nil) {
        self.workspace = workspace
        self.localDashboard = workspace.localDashboard
        self.onFirstFrameReady = onFirstFrameReady
        StartupProfiler.markWindowCreated()
    }

    @MainActor
    public init(viewModel: DashboardViewModel) {
        let ws = WorkspaceViewModel(
            localDashboard: viewModel,
            settingsStore: SettingsStore(),
            credentialStore: InMemoryCredentialStore(),
            discoveryService: NullDeviceDiscoveryService(),
            clientFactory: DefaultMacRemoteAgentClientFactory(),
            startDiscovery: false,
            restoreSavedLayout: false
        )
        self.workspace = ws
        self.localDashboard = viewModel
        self.onFirstFrameReady = nil
    }

    public var body: some View {
        let _ = themeManager.revision
        GeometryReader { geo in
            VStack(spacing: 0) {
                titlebar
                    .frame(height: CGFloat(ObsidianDesignTokens.titlebarHeight))

                ZStack {
                    if workspace.isSingleLocalPane {
                        if localDashboard.isMiniStrip {
                            MiniStripView(viewModel: localDashboard)
                        } else {
                            BentoGridView(viewModel: localDashboard)
                        }
                    } else {
                        WorkspacePaneHostView(workspace: workspace)
                    }

                    if workspace.isDeviceSelectorOpen {
                        DeviceSelectorModal(
                            viewModel: workspace.deviceSelector,
                            onActivateItem: { item, invertAxis in
                                Task { await workspace.activateDeviceSelectorItem(item, invertAxis: invertAxis) }
                            },
                            onConfirmPairing: {
                                Task { _ = await workspace.confirmInlinePairing() }
                            },
                            onConfirmDeploy: {
                                Task { _ = await workspace.confirmSshDeploy() }
                            },
                            onCancelDeploy: {
                                workspace.cancelSshDeploy()
                            },
                            onForgetDevice: { deviceId in
                                workspace.forgetSavedRemoteDevice(deviceId)
                            },
                            onRepairDevice: { deviceId in
                                Task { await workspace.beginRepairSavedDevice(deviceId) }
                            },
                            onUpdateDevice: { deviceId in
                                workspace.openSshUpdateForDevice(deviceId)
                            },
                            onScanLan: {
                                Task { await workspace.scanLan() }
                            },
                            onClose: { workspace.closeActiveModal() }
                        )
                    }

                    if workspace.isPickerOpen {
                        ProcessPickerModal(
                            viewModel: workspace.processPicker,
                            onSelectPid: { pid in
                                Task { await workspace.openProcessDetail(pid: pid) }
                            },
                            onClose: { workspace.closeActiveModal() }
                        )
                    }

                    if workspace.isDetailOpen {
                        ProcessDetailModal(
                            viewModel: workspace.processDetail,
                            onClose: { workspace.closeActiveModal() }
                        )
                    }

                    if workspace.isCommandPaletteOpen {
                        CommandPaletteModal(
                            viewModel: workspace.commandPalette,
                            onActivate: { commandId in
                                workspace.closeActiveModal()
                                Task { await workspace.executeCommand(commandId, recordMru: true) }
                            },
                            onClose: { workspace.closeActiveModal() }
                        )
                    }

                    if workspace.isSettingsOpen {
                        SettingsModal(
                            viewModel: workspace.settingsModal,
                            onClose: { workspace.closeActiveModal() }
                        )
                    }
                }
                .frame(maxWidth: .infinity, maxHeight: .infinity)
            }
            .background(ObsidianTheme.canvas)
            .overlay(
                Rectangle()
                    .stroke(ObsidianTheme.hairlineBorder, lineWidth: 1)
                    .allowsHitTesting(false)
            )
            .background(
                MacWindowConfigurator(
                    workspace: workspace,
                    alwaysOnTop: workspace.alwaysOnTop,
                    themeRevision: themeManager.revision
                )
            )
            .onAppear {
                StartupProfiler.markWindowShown()
                workspace.updateWindowViewportSize(
                    width: Double(geo.size.width),
                    height: max(1.0, Double(geo.size.height) - ObsidianDesignTokens.titlebarHeight)
                )
                if !didNotifyFirstFrame {
                    didNotifyFirstFrame = true
                    let callback = onFirstFrameReady
                    Task { @MainActor in
                        callback?()
                    }
                }
            }
            .onChange(of: geo.size) { newSize in
                workspace.updateWindowViewportSize(
                    width: Double(newSize.width),
                    height: max(1.0, Double(newSize.height) - ObsidianDesignTokens.titlebarHeight)
                )
            }
        }
        .frame(
            minWidth: CGFloat(WindowBoundsClamper.minWidth),
            minHeight: CGFloat(WindowBoundsClamper.minHeight)
        )
        .preferredColorScheme(themeManager.palette.isLight ? .light : .dark)
    }

    private var titlebar: some View {
        HStack(spacing: 8) {
            // Reserve space on the left for native macOS traffic lights (close / minimize / zoom)
            Color.clear.frame(width: 68, height: 1)
                .layoutPriority(1)

            // Pressable TESSEL Brand Menu Button (collapses wordmark text in MiniStrip while logo remains clickable)
            Menu {
                Button(menuLabel("Command Palette", workspace.commandPaletteShortcutText)) {
                    workspace.openCommandPalette()
                }
                Button(menuLabel("Settings", workspace.settingsShortcutText)) {
                    workspace.openSettings(.general)
                }

                Divider()

                Button(menuLabel("Devices", workspace.devicesShortcutText)) {
                    workspace.openDeviceSelector()
                }
                Button(menuLabel("Processes", workspace.processesShortcutText)) {
                    Task { await workspace.openProcessPicker() }
                }
                Button(menuLabel(workspace.alwaysOnTop ? "✓ Always on Top" : "Always on Top", workspace.alwaysOnTopShortcutText)) {
                    workspace.toggleAlwaysOnTop()
                }

                Menu("Sampling Cadence") {
                    Button(workspace.isFastCadence ? "✓ 0.5s (Fast)" : "0.5s (Fast)") {
                        workspace.setSamplingInterval(AppSettings.fastIntervalMs)
                    }
                    Button(workspace.isDefaultCadence ? "✓ 1s (Default)" : "1s (Default)") {
                        workspace.setSamplingInterval(AppSettings.defaultIntervalMs)
                    }
                    Button(workspace.isSlowCadence ? "✓ 2s (Slow)" : "2s (Slow)") {
                        workspace.setSamplingInterval(AppSettings.slowIntervalMs)
                    }
                }

                Divider()

                Button("Check for Updates…") {
                    Task { await workspace.executeCommand(CommandIds.checkForUpdates) }
                }
                Button(menuLabel("Restart Tessel", workspace.restartShortcutText)) {
                    Task { await workspace.executeCommand(CommandIds.restartApp) }
                }
                Button(menuLabel("Quit Tessel", workspace.quitShortcutText)) {
                    Task { await workspace.executeCommand(CommandIds.quitApp) }
                }
            } label: {
                HStack(spacing: 6) {
                    TesselLogoMark()
                        .frame(width: 16, height: 16)
                    if !workspace.isWindowMiniStrip {
                        Text(ObsidianDesignTokens.wordmark)
                            .font(ObsidianTheme.monoFont(size: 11.5, weight: .semibold))
                            .foregroundColor(ObsidianTheme.primaryText)
                    }
                    Text("▾")
                        .font(ObsidianTheme.uiFont(size: 9))
                        .foregroundColor(ObsidianTheme.mutedText)
                }
                .padding(.horizontal, 6)
                .padding(.vertical, 3)
                .contentShape(Rectangle())
            }
            .menuStyle(.borderlessButton)
            .menuIndicator(.hidden)
            .fixedSize()
            .help("Tessel Menu")

            Spacer(minLength: 0)
        }
        .background(ObsidianTheme.canvas)
        .overlay(alignment: .bottom) {
            Rectangle().fill(ObsidianTheme.hairlineBorder).frame(height: 1)
        }
    }

    private func menuLabel(_ title: String, _ shortcut: String) -> String {
        shortcut.isEmpty ? title : "\(title)  (\(shortcut))"
    }
}

/// AppKit bridge configuring frameless NSWindow chrome, Always-on-Top floating level,
/// Close-to-Menu-Bar lifecycle, clamped bounds persistence, and customizable local keyboard shortcut routing.
private struct MacWindowConfigurator: NSViewRepresentable {
    let workspace: WorkspaceViewModel
    let alwaysOnTop: Bool
    let themeRevision: Int

    func makeCoordinator() -> Coordinator {
        Coordinator(workspace: workspace)
    }

    func makeNSView(context: Context) -> NSView {
        let view = NSView()
        DispatchQueue.main.async { [weak view] in
            guard let window = view?.window else { return }
            context.coordinator.attach(to: window)
        }
        return view
    }

    func updateNSView(_ nsView: NSView, context: Context) {
        DispatchQueue.main.async { [weak nsView] in
            guard let window = nsView?.window else { return }
            context.coordinator.attach(to: window)
            window.level = alwaysOnTop ? .floating : .normal
            window.backgroundColor = NSColor(ObsidianTheme.canvas)
        }
    }

    @MainActor
    final class Coordinator: NSObject, NSWindowDelegate {
        private let workspace: WorkspaceViewModel
        private weak var attachedWindow: NSWindow?
        private var keyMonitor: Any?
        private var lastNormalFrame: NSRect?

        init(workspace: WorkspaceViewModel) {
            self.workspace = workspace
        }

        deinit {
            if let monitor = keyMonitor {
                NSEvent.removeMonitor(monitor)
            }
        }

        func attach(to window: NSWindow) {
            guard attachedWindow !== window else { return }
            attachedWindow = window
            window.delegate = self
            window.title = ObsidianDesignTokens.appName
            window.titleVisibility = .hidden
            window.titlebarAppearsTransparent = true
            window.isMovableByWindowBackground = true
            window.backgroundColor = NSColor(ObsidianTheme.canvas)
            window.styleMask.insert(.fullSizeContentView)
            window.minSize = NSSize(width: WindowBoundsClamper.minWidth, height: WindowBoundsClamper.minHeight)
            window.level = workspace.alwaysOnTop ? .floating : .normal

            let screens = NSScreen.screens
            let unionRect = screens.isEmpty
                ? CGRect(x: 0, y: 0, width: 1920, height: 1080)
                : screens.map(\.visibleFrame).reduce(screens[0].visibleFrame) { $0.union($1) }
            let s = workspace.localDashboard.settings
            let clamped = WindowBoundsClamper.clamp(
                savedLeft: s.windowLeft,
                savedTop: s.windowTop,
                savedWidth: s.windowWidth,
                savedHeight: s.windowHeight,
                virtualLeft: Double(unionRect.origin.x),
                virtualTop: Double(unionRect.origin.y),
                virtualWidth: Double(unionRect.width),
                virtualHeight: Double(unionRect.height)
            )
            let frame = NSRect(x: clamped.left, y: clamped.top, width: clamped.width, height: clamped.height)
            window.setFrame(frame, display: true)
            lastNormalFrame = frame

            workspace.onShowWindow = { [weak window] in
                guard let window else { return }
                window.makeKeyAndOrderFront(nil)
                NSApp.activate(ignoringOtherApps: true)
            }
            workspace.onResetWindowBounds = { [weak window, weak self] in
                guard let window else { return }
                let screens = NSScreen.screens
                let union = screens.isEmpty
                    ? CGRect(x: 0, y: 0, width: 1920, height: 1080)
                    : screens.map(\.visibleFrame).reduce(screens[0].visibleFrame) { $0.union($1) }
                let reset = WindowBoundsClamper.clamp(
                    savedLeft: nil, savedTop: nil, savedWidth: 1240, savedHeight: 780,
                    virtualLeft: Double(union.origin.x), virtualTop: Double(union.origin.y),
                    virtualWidth: Double(union.width), virtualHeight: Double(union.height)
                )
                let rect = NSRect(x: reset.left, y: reset.top, width: reset.width, height: reset.height)
                window.setFrame(rect, display: true)
                self?.lastNormalFrame = rect
                self?.workspace.saveWindowBounds(left: reset.left, top: reset.top, width: reset.width, height: reset.height)
            }

            installKeyMonitor()
        }

        func windowDidResize(_ notification: Notification) { captureNormalFrame() }
        func windowDidMove(_ notification: Notification) { captureNormalFrame() }

        func windowShouldClose(_ sender: NSWindow) -> Bool {
            if let frame = lastNormalFrame {
                workspace.saveWindowBounds(
                    left: Double(frame.origin.x),
                    top: Double(frame.origin.y),
                    width: Double(frame.width),
                    height: Double(frame.height)
                )
            }
            if workspace.localDashboard.settings.minimizeToTray && !workspace.isExplicitQuitRequested {
                sender.orderOut(nil)
                return false
            }
            return true
        }

        func windowWillClose(_ notification: Notification) {
            if let frame = lastNormalFrame {
                workspace.saveWindowBounds(
                    left: Double(frame.origin.x),
                    top: Double(frame.origin.y),
                    width: Double(frame.width),
                    height: Double(frame.height)
                )
            }
            workspace.stopAll()
            if let monitor = keyMonitor {
                NSEvent.removeMonitor(monitor)
                keyMonitor = nil
            }
        }

        private func captureNormalFrame() {
            guard let window = attachedWindow,
                  !window.isMiniaturized,
                  !window.isZoomed,
                  window.frame.width >= WindowBoundsClamper.minWidth,
                  window.frame.height >= WindowBoundsClamper.minHeight else {
                return
            }
            lastNormalFrame = window.frame
        }

        private func installKeyMonitor() {
            guard keyMonitor == nil else { return }
            keyMonitor = NSEvent.addLocalMonitorForEvents(matching: .keyDown) { [weak self] event in
                guard let self else { return event }
                return self.handleKeyDown(event) ? nil : event
            }
        }

        private func handleKeyDown(_ event: NSEvent) -> Bool {
            let flags = event.modifierFlags.intersection(.deviceIndependentFlagsMask)

            // Active shortcut recording inside Settings -> Shortcuts takes highest priority
            if workspace.isSettingsOpen && workspace.settingsModal.isRecordingShortcut {
                if event.keyCode == 53 { // Escape cancels recording without closing Settings
                    workspace.settingsModal.cancelRecording()
                    return true
                }
                if event.keyCode == 51 || event.keyCode == 117 { // Delete / Forward Delete unbinds
                    if let targetId = workspace.settingsModal.recordingCommandId {
                        workspace.settingsModal.unbindCommand(targetId)
                    }
                    return true
                }
                if let chord = Self.buildChord(from: event) {
                    _ = workspace.settingsModal.tryApplyRecordedChord(chord)
                    return true
                }
                return true
            }

            // High-priority global commands that work even when another modal is open
            if let chord = Self.buildChord(from: event),
               let matchedId = workspace.shortcutMap.matchCommand(for: chord) {
                if matchedId == CommandIds.openCommandPalette ||
                   matchedId == CommandIds.openSettings ||
                   matchedId == CommandIds.toggleAlwaysOnTop ||
                   matchedId == CommandIds.openDeviceSelector ||
                   matchedId == CommandIds.openProcessPicker {
                    Task { @MainActor in await workspace.executeCommand(matchedId) }
                    return true
                }
            }

            // Modal-active keyboard routing
            if workspace.isAnyModalOpen {
                let isCloseChord = event.keyCode == 53 ||
                    (Self.buildChord(from: event).flatMap { workspace.shortcutMap.matchCommand(for: $0) } == CommandIds.closePane)
                if isCloseChord {
                    workspace.closeActiveModal()
                    return true
                }

                if workspace.isCommandPaletteOpen {
                    if event.keyCode == 125 { workspace.commandPalette.moveSelection(delta: 1); return true }
                    if event.keyCode == 126 { workspace.commandPalette.moveSelection(delta: -1); return true }
                    if event.keyCode == 36 || event.keyCode == 76 {
                        if let item = workspace.commandPalette.selectedItem {
                            workspace.closeActiveModal()
                            Task { @MainActor in await workspace.executeCommand(item.id, recordMru: true) }
                        }
                        return true
                    }
                    return false
                }

                if workspace.isDeviceSelectorOpen {
                    if workspace.deviceSelector.isPairingMode {
                        if event.keyCode == 36 || event.keyCode == 76 {
                            Task { @MainActor in _ = await workspace.confirmInlinePairing() }
                            return true
                        }
                        return false
                    }
                    if workspace.deviceSelector.isDeployMode {
                        if event.keyCode == 36 || event.keyCode == 76 {
                            Task { @MainActor in _ = await workspace.confirmSshDeploy() }
                            return true
                        }
                        return false
                    }
                    if event.keyCode == 125 { workspace.deviceSelector.selectNext(); return true }
                    if event.keyCode == 126 { workspace.deviceSelector.selectPrevious(); return true }
                    if (event.keyCode == 51 || event.keyCode == 117),
                       workspace.deviceSelector.searchQuery.isEmpty,
                       let item = workspace.deviceSelector.selectedItem,
                       item.isSavedRemote {
                        if workspace.deviceSelector.requestOrConfirmForget(item.deviceId) {
                            workspace.forgetSavedRemoteDevice(item.deviceId)
                        }
                        return true
                    }
                    if event.keyCode == 36 || event.keyCode == 76 {
                        if let item = workspace.deviceSelector.selectedItem {
                            let invert = flags.contains(.shift)
                            Task { @MainActor in await workspace.activateDeviceSelectorItem(item, invertAxis: invert) }
                        }
                        return true
                    }
                    return false
                }

                if workspace.isPickerOpen {
                    if flags.contains(.option) && event.keyCode == 123 { workspace.processPicker.cycleSortLeft(); return true }
                    if flags.contains(.option) && event.keyCode == 124 { workspace.processPicker.cycleSortRight(); return true }
                    if event.keyCode == 125 { workspace.processPicker.selectNext(); return true }
                    if event.keyCode == 126 { workspace.processPicker.selectPrevious(); return true }
                    if event.keyCode == 36 || event.keyCode == 76 {
                        if let pid = workspace.processPicker.selectedPid {
                            Task { @MainActor in await workspace.openProcessDetail(pid: pid) }
                        }
                        return true
                    }
                }
                return false
            }

            // No modal open: dispatch any bound customizable shortcut
            if let chord = Self.buildChord(from: event),
               let commandId = workspace.shortcutMap.matchCommand(for: chord) {
                Task { @MainActor in await workspace.executeCommand(commandId) }
                return true
            }

            return false
        }

        private static func buildChord(from event: NSEvent) -> ShortcutChord? {
            let flags = event.modifierFlags.intersection(.deviceIndependentFlagsMask)
            let primary = flags.contains(.command) || flags.contains(.control)
            let alt = flags.contains(.option)
            let shift = flags.contains(.shift)

            let token: String?
            switch event.keyCode {
            case 123: token = "Left"
            case 124: token = "Right"
            case 126: token = "Up"
            case 125: token = "Down"
            case 24, 69: token = "Plus"
            case 27, 78: token = "Minus"
            case 43: token = "Comma"
            case 47: token = "Period"
            case 44: token = "Slash"
            case 49: token = "Space"
            case 48: token = "Tab"
            case 122: token = "F1"
            case 120: token = "F2"
            case 99: token = "F3"
            case 118: token = "F4"
            case 96: token = "F5"
            case 97: token = "F6"
            case 98: token = "F7"
            case 100: token = "F8"
            case 101: token = "F9"
            case 109: token = "F10"
            case 103: token = "F11"
            case 111: token = "F12"
            default:
                let chars = event.charactersIgnoringModifiers?.uppercased() ?? ""
                token = ShortcutChord.normalizeKeyToken(chars)
            }

            guard let keyToken = token else { return nil }
            var parts: [String] = []
            if primary { parts.append("Primary") }
            if alt { parts.append("Alt") }
            if shift { parts.append("Shift") }
            parts.append(keyToken)
            return ShortcutChord.parse(parts.joined(separator: "+"))
        }
    }
}
