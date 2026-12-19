import AppKit
import SwiftUI
import TesselCore

/// Root Obsidian Telemetry macOS window with slim 32pt titlebar (leaving room for native top-left traffic lights),
/// adaptive BentoGrid / MiniStrip surface, keyboard-first process modals, and AppKit window ergonomics.
public struct MainWindowView: View {
    @ObservedObject public var viewModel: DashboardViewModel

    public init(viewModel: DashboardViewModel) {
        self.viewModel = viewModel
    }

    public var body: some View {
        GeometryReader { geo in
            VStack(spacing: 0) {
                titlebar
                    .frame(height: CGFloat(ObsidianDesignTokens.titlebarHeight))

                ZStack {
                    if viewModel.isMiniStrip {
                        MiniStripView(viewModel: viewModel)
                    } else {
                        BentoGridView(viewModel: viewModel)
                    }

                    if viewModel.isPickerOpen {
                        ProcessPickerModal(
                            viewModel: viewModel.processPicker,
                            onSelectPid: { pid in
                                Task { await viewModel.openProcessDetail(pid: pid) }
                            },
                            onClose: { viewModel.closeActiveModal() }
                        )
                    }

                    if viewModel.isDetailOpen {
                        ProcessDetailModal(
                            viewModel: viewModel.processDetail,
                            onClose: { viewModel.closeActiveModal() }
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
                    viewModel: viewModel,
                    alwaysOnTop: viewModel.alwaysOnTop
                )
            )
            .onAppear {
                viewModel.updateViewportSize(
                    width: Double(geo.size.width),
                    height: max(1.0, Double(geo.size.height) - ObsidianDesignTokens.titlebarHeight)
                )
            }
            .onChange(of: geo.size) { newSize in
                viewModel.updateViewportSize(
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

            if !viewModel.isMiniStrip {
                HStack(spacing: 7) {
                    TesselLogoMark()
                        .frame(width: 16, height: 16)
                    Text(ObsidianDesignTokens.wordmark)
                        .font(ObsidianTheme.monoFont(size: 11.5, weight: .semibold))
                        .foregroundColor(ObsidianTheme.primaryText)
                }
            }

            // Sampling Cadence Pill (0.5s | 1s | 2s)
            HStack(spacing: 1) {
                cadenceButton("0.5s", ms: AppSettings.fastIntervalMs, active: viewModel.isFastCadence)
                cadenceButton("1s", ms: AppSettings.defaultIntervalMs, active: viewModel.isDefaultCadence)
                cadenceButton("2s", ms: AppSettings.slowIntervalMs, active: viewModel.isSlowCadence)
            }
            .padding(1)
            .background(ObsidianTheme.cardSurface)
            .clipShape(RoundedRectangle(cornerRadius: 4, style: .continuous))
            .overlay(
                RoundedRectangle(cornerRadius: 4, style: .continuous)
                    .stroke(ObsidianTheme.hairlineBorder, lineWidth: 1)
            )

            Spacer(minLength: 0)

            // Cmd+P Processes Button (collapsed < 380pt)
            if !viewModel.isMiniStrip {
                Button(action: {
                    Task { await viewModel.openProcessPicker() }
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

            // Cmd+T Always-on-Top Pin Button
            Button(action: { viewModel.toggleAlwaysOnTop() }) {
                Text("PIN")
                    .font(ObsidianTheme.monoFont(size: 10, weight: .semibold))
                    .foregroundColor(viewModel.alwaysOnTop ? ObsidianTheme.severityNominal : ObsidianTheme.mutedText)
                    .padding(.horizontal, 6)
                    .padding(.vertical, 3)
                    .background(viewModel.alwaysOnTop ? ObsidianTheme.severityNominal.opacity(0.14) : ObsidianTheme.cardSurface)
                    .clipShape(RoundedRectangle(cornerRadius: 4, style: .continuous))
                    .overlay(
                        RoundedRectangle(cornerRadius: 4, style: .continuous)
                            .stroke(viewModel.alwaysOnTop ? ObsidianTheme.severityNominal : ObsidianTheme.hairlineBorder, lineWidth: 1)
                    )
            }
            .buttonStyle(.plain)
            .help("Toggle Always-on-Top (⌘T)")
            .padding(.trailing, 8)
        }
        .background(ObsidianTheme.canvas)
        .overlay(alignment: .bottom) {
            Rectangle().fill(ObsidianTheme.hairlineBorder).frame(height: 1)
        }
    }

    private func cadenceButton(_ label: String, ms: Int, active: Bool) -> some View {
        Button(action: { viewModel.setSamplingInterval(ms) }) {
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
    let viewModel: DashboardViewModel
    let alwaysOnTop: Bool

    func makeCoordinator() -> Coordinator {
        Coordinator(viewModel: viewModel)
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
        private let viewModel: DashboardViewModel
        private weak var attachedWindow: NSWindow?
        private var keyMonitor: Any?
        private var lastNormalFrame: NSRect?

        init(viewModel: DashboardViewModel) {
            self.viewModel = viewModel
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
            window.level = viewModel.alwaysOnTop ? .floating : .normal

            // Restore saved window bounds clamped safely to current screens
            let screens = NSScreen.screens
            let unionRect = screens.isEmpty
                ? CGRect(x: 0, y: 0, width: 1920, height: 1080)
                : screens.map(\.visibleFrame).reduce(screens[0].visibleFrame) { $0.union($1) }
            let clamped = WindowBoundsClamper.clamp(
                savedLeft: viewModel.settings.windowLeft,
                savedTop: viewModel.settings.windowTop,
                savedWidth: viewModel.settings.windowWidth,
                savedHeight: viewModel.settings.windowHeight,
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

        func windowDidResize(_ notification: Notification) {
            captureNormalFrame()
        }

        func windowDidMove(_ notification: Notification) {
            captureNormalFrame()
        }

        func windowWillClose(_ notification: Notification) {
            if let frame = lastNormalFrame {
                viewModel.saveWindowBounds(
                    left: Double(frame.origin.x),
                    top: Double(frame.origin.y),
                    width: Double(frame.width),
                    height: Double(frame.height)
                )
            }
            viewModel.stopPolling()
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

            // Cmd+P (or Ctrl+P alias): Open / refocus Process Picker
            if (flags.contains(.command) || flags.contains(.control)) && chars == "p" {
                Task { @MainActor in await viewModel.openProcessPicker() }
                return true
            }

            // Cmd+T (or Ctrl+T alias): Toggle Always-on-Top
            if (flags.contains(.command) || flags.contains(.control)) && chars == "t" {
                viewModel.toggleAlwaysOnTop()
                return true
            }

            // Esc or Cmd+W (when modal open): Close active modal
            if viewModel.isAnyModalOpen {
                if event.keyCode == 53 || ((flags.contains(.command) || flags.contains(.control)) && chars == "w") {
                    viewModel.closeActiveModal()
                    return true
                }
            }

            // Process Picker keyboard navigation
            if viewModel.isPickerOpen {
                // Option+Left / Option+Right cycle sort columns
                if flags.contains(.option) && event.keyCode == 123 {
                    viewModel.processPicker.cycleSortLeft()
                    return true
                }
                if flags.contains(.option) && event.keyCode == 124 {
                    viewModel.processPicker.cycleSortRight()
                    return true
                }
                // Down / Up arrow selection
                if event.keyCode == 125 {
                    viewModel.processPicker.selectNext()
                    return true
                }
                if event.keyCode == 126 {
                    viewModel.processPicker.selectPrevious()
                    return true
                }
                // Return / Enter opens Process Detail
                if event.keyCode == 36 || event.keyCode == 76 {
                    if let pid = viewModel.processPicker.selectedPid {
                        Task { @MainActor in await viewModel.openProcessDetail(pid: pid) }
                    }
                    return true
                }
            }

            return false
        }
    }
}
