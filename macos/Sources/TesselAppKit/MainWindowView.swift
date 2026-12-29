import AppKit
import SwiftUI
import TesselCore

/// Root Obsidian Telemetry macOS window with slim 32pt titlebar (leaving room for native top-left traffic lights),
/// single-local-pane visual invariance OR binary split-tree multi-pane workspace, `Cmd+N` Device Selector,
/// focused-pane `Cmd+P` Process Picker, and reliable `NSEvent` shortcut routing.
public struct MainWindowView: View {
    @ObservedObject public var workspace: WorkspaceViewModel
    @ObservedObject public var localDashboard: DashboardViewModel

    public init(workspace: WorkspaceViewModel) {
        self.workspace = workspace
        self.localDashboard = workspace.localDashboard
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
    }

    public var body: some View {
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
                            onForgetDevice: { deviceId in
                                workspace.forgetSavedRemoteDevice(deviceId)
                            },
                            onRepairDevice: { deviceId in
                                Task { await workspace.beginRepairSavedDevice(deviceId) }
                            },
                            onUpdateDevice: { deviceId in
                                workspace.openSshUpdateForDevice(deviceId)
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
                    alwaysOnTop: workspace.alwaysOnTop
                )
            )
            .onAppear {
                workspace.updateWindowViewportSize(
                    width: Double(geo.size.width),
                    height: max(1.0, Double(geo.size.height) - ObsidianDesignTokens.titlebarHeight)
                )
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
        .preferredColorScheme(.dark)
    }

    private var titlebar: some View {
        HStack(spacing: 8) {
            // Reserve space on the left for native macOS traffic lights (close / minimize / zoom)
            Color.clear.frame(width: 68, height: 1)
                .layoutPriority(1)

            if !workspace.isWindowMiniStrip {
                HStack(spacing: 7) {
                    TesselLogoMark()
                        .frame(width: 16, height: 16)
                    Text(ObsidianDesignTokens.wordmark)
                        .font(ObsidianTheme.monoFont(size: 11.5, weight: .semibold))
                        .foregroundColor(ObsidianTheme.primaryText)
                }
                .fixedSize()
                .layoutPriority(1)
            }

            // Sampling Cadence Pill (0.5s | 1s | 2s)
            HStack(spacing: 1) {
                cadenceButton("0.5s", ms: AppSettings.fastIntervalMs, active: workspace.isFastCadence)
                cadenceButton("1s", ms: AppSettings.defaultIntervalMs, active: workspace.isDefaultCadence)
                cadenceButton("2s", ms: AppSettings.slowIntervalMs, active: workspace.isSlowCadence)
            }
            .padding(1)
            .background(ObsidianTheme.cardSurface)
            .clipShape(RoundedRectangle(cornerRadius: 4, style: .continuous))
            .overlay(
                RoundedRectangle(cornerRadius: 4, style: .continuous)
                    .stroke(ObsidianTheme.hairlineBorder, lineWidth: 1)
            )
            .fixedSize()
            .layoutPriority(1)

            // Cmd+N Devices & Cmd+P Processes Buttons (dynamically hidden when window is too narrow)
            if !workspace.isWindowMiniStrip {
                ViewThatFits(in: .horizontal) {
                    HStack(spacing: 8) {
                        Button(action: { workspace.openDeviceSelector() }) {
                            HStack(spacing: 5) {
                                Text("Devices")
                                    .font(ObsidianTheme.uiFont(size: 10.5, weight: .medium))
                                    .foregroundColor(ObsidianTheme.secondaryText)
                                Text("⌘N")
                                    .font(ObsidianTheme.monoFont(size: 10, weight: .semibold))
                                    .foregroundColor(ObsidianTheme.severityNominal)
                            }
                            .padding(.horizontal, 6)
                            .padding(.vertical, 3)
                            .background(ObsidianTheme.cardSurface)
                            .clipShape(RoundedRectangle(cornerRadius: 4, style: .continuous))
                            .overlay(
                                RoundedRectangle(cornerRadius: 4, style: .continuous)
                                    .stroke(ObsidianTheme.hairlineBorder, lineWidth: 1)
                            )
                        }
                        .buttonStyle(.plain)
                        .help("Open Device Selector (⌘N)")

                        Button(action: {
                            Task { await workspace.openProcessPicker() }
                        }) {
                            HStack(spacing: 5) {
                                Text("Processes")
                                    .font(ObsidianTheme.uiFont(size: 10.5, weight: .medium))
                                    .foregroundColor(ObsidianTheme.secondaryText)
                                Text("⌘P")
                                    .font(ObsidianTheme.monoFont(size: 10, weight: .semibold))
                                    .foregroundColor(ObsidianTheme.severityNominal)
                            }
                            .padding(.horizontal, 6)
                            .padding(.vertical, 3)
                            .background(ObsidianTheme.cardSurface)
                            .clipShape(RoundedRectangle(cornerRadius: 4, style: .continuous))
                            .overlay(
                                RoundedRectangle(cornerRadius: 4, style: .continuous)
                                    .stroke(ObsidianTheme.hairlineBorder, lineWidth: 1)
                            )
                        }
                        .buttonStyle(.plain)
                        .help("Open Process Picker (⌘P)")
                    }
                    .fixedSize()

                    Color.clear.frame(width: 0, height: 1)
                }
                .frame(maxWidth: .infinity, alignment: .trailing)
            } else {
                Spacer(minLength: 0)
            }

            // Cmd+T Always-on-Top Pin Button (unchanged)
            Button(action: { workspace.toggleAlwaysOnTop() }) {
                Text("PIN")
                    .font(ObsidianTheme.monoFont(size: 10, weight: .semibold))
                    .foregroundColor(workspace.alwaysOnTop ? ObsidianTheme.severityNominal : ObsidianTheme.mutedText)
                    .padding(.horizontal, 6)
                    .padding(.vertical, 3)
                    .background(workspace.alwaysOnTop ? ObsidianTheme.severityNominal.opacity(0.14) : ObsidianTheme.cardSurface)
                    .clipShape(RoundedRectangle(cornerRadius: 4, style: .continuous))
                    .overlay(
                        RoundedRectangle(cornerRadius: 4, style: .continuous)
                            .stroke(workspace.alwaysOnTop ? ObsidianTheme.severityNominal : ObsidianTheme.hairlineBorder, lineWidth: 1)
                    )
            }
            .buttonStyle(.plain)
            .help("Toggle Always-on-Top (⌘T)")
            .fixedSize()
            .layoutPriority(1)
            .padding(.trailing, 8)
        }
        .background(ObsidianTheme.canvas)
        .overlay(alignment: .bottom) {
            Rectangle().fill(ObsidianTheme.hairlineBorder).frame(height: 1)
        }
    }

    private func cadenceButton(_ label: String, ms: Int, active: Bool) -> some View {
        Button(action: { workspace.setSamplingInterval(ms) }) {
            Text(label)
                .font(ObsidianTheme.monoFont(size: 10, weight: .medium))
                .foregroundColor(active ? ObsidianTheme.severityNominal : ObsidianTheme.mutedText)
                .padding(.horizontal, 5)
                .padding(.vertical, 2)
                .background(active ? ObsidianTheme.secondarySurface : Color.clear)
                .clipShape(RoundedRectangle(cornerRadius: 3, style: .continuous))
        }
        .buttonStyle(.plain)
        .help("\(label) sampling interval")
    }
}

/// AppKit bridge configuring frameless dark NSWindow chrome, Always-on-Top floating level,
/// clamped window bounds restoration/persistence, and reliable local keyboard shortcut routing.
private struct MacWindowConfigurator: NSViewRepresentable {
    let workspace: WorkspaceViewModel
    let alwaysOnTop: Bool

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

            installKeyMonitor()
        }

        func windowDidResize(_ notification: Notification) { captureNormalFrame() }
        func windowDidMove(_ notification: Notification) { captureNormalFrame() }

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
            let chars = event.charactersIgnoringModifiers?.lowercased() ?? ""
            let isCmdOrCtrl = flags.contains(.command) || flags.contains(.control)

            // Cmd+T: Toggle Always-on-Top (preserved unchanged)
            if isCmdOrCtrl && !flags.contains(.option) && !flags.contains(.shift) && chars == "t" {
                workspace.toggleAlwaysOnTop()
                return true
            }

            // Cmd+N: Open Device Selector
            if isCmdOrCtrl && !flags.contains(.option) && !flags.contains(.shift) && chars == "n" {
                workspace.openDeviceSelector()
                return true
            }

            // Cmd+P: Open Process Picker scoped to focused pane
            if isCmdOrCtrl && !flags.contains(.option) && !flags.contains(.shift) && chars == "p" {
                Task { @MainActor in await workspace.openProcessPicker() }
                return true
            }

            // Intercept Cmd+W before AppKit performClose so it closes active modal first, else closes pane
            if isCmdOrCtrl && !flags.contains(.option) && !flags.contains(.shift) && chars == "w" {
                if workspace.isAnyModalOpen {
                    workspace.closeActiveModal()
                } else {
                    workspace.closeFocusedPane()
                }
                return true
            }

            // Modal-active keyboard routing
            if workspace.isAnyModalOpen {
                if event.keyCode == 53 { // Escape
                    workspace.closeActiveModal()
                    return true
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

            // Multi-pane shortcuts (only when no modal is open)
            if isCmdOrCtrl && !flags.contains(.option) && !flags.contains(.shift) && chars == "e" {
                workspace.toggleMaximizeFocusedPane()
                return true
            }

            // Option+Shift+Arrows (structural move) checked BEFORE Option+Arrows (spatial focus)
            if flags.contains(.option) && flags.contains(.shift), let dir = Self.arrowDirection(keyCode: event.keyCode) {
                workspace.moveFocusedPane(dir)
                return true
            }

            if flags.contains(.option) && !flags.contains(.shift) {
                if let dir = Self.arrowDirection(keyCode: event.keyCode) {
                    workspace.focusDirection(dir)
                    return true
                }
                // Match physical keyCodes (24 = '=', 69 = numpad '+'; 27 = '-', 78 = numpad '-') so Option+= ('≠') works reliably
                if event.keyCode == 24 || event.keyCode == 69 || chars == "=" || chars == "+" {
                    workspace.resizeFocusedPane(deltaRatio: PaneWorkspaceEngine.defaultResizeStep)
                    return true
                }
                if event.keyCode == 27 || event.keyCode == 78 || chars == "-" {
                    workspace.resizeFocusedPane(deltaRatio: -PaneWorkspaceEngine.defaultResizeStep)
                    return true
                }
            }

            return false
        }

        private static func arrowDirection(keyCode: UInt16) -> PaneDirection? {
            switch keyCode {
            case 123: return .left
            case 124: return .right
            case 126: return .up
            case 125: return .down
            default: return nil
            }
        }
    }
}
