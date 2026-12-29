import AppKit
import SwiftUI
import TesselCore

/// Renders the binary split-tree multi-pane workspace on macOS with slim 22pt Obsidian pane headers,
/// active cyan focus accents, dimmed `RECONNECTING` state, and draggable 4pt splitters.
public struct WorkspacePaneHostView: View {
    @ObservedObject public var workspace: WorkspaceViewModel

    public init(workspace: WorkspaceViewModel) {
        self.workspace = workspace
    }

    public var body: some View {
        GeometryReader { geo in
            let w = max(1.0, Double(geo.size.width))
            let h = max(1.0, Double(geo.size.height))
            let plan = PaneWorkspaceEngine.computeLayout(state: workspace.workspaceState, width: w, height: h)

            ZStack(alignment: .topLeading) {
                ForEach(plan.panes, id: \.paneId) { rect in
                    if let pane = workspace.pane(forDeviceId: rect.deviceId) {
                        PaneContainerView(
                            pane: pane,
                            paneId: rect.paneId,
                            width: rect.width,
                            height: rect.height,
                            onFocus: { workspace.focusPane(rect.paneId) },
                            onToggleMaximize: {
                                workspace.focusPane(rect.paneId)
                                workspace.toggleMaximizeFocusedPane()
                            },
                            onClose: { workspace.closePane(rect.paneId) },
                            onUpdateAgent: { workspace.openSshUpdateForDevice(pane.deviceId) },
                            onRepairAgent: { Task { await workspace.beginRepairSavedDevice(pane.deviceId) } }
                        )
                        .frame(width: CGFloat(rect.width), height: CGFloat(rect.height))
                        .offset(x: CGFloat(rect.x), y: CGFloat(rect.y))
                    }
                }

                ForEach(plan.splitters, id: \.splitId) { split in
                    Rectangle()
                        .fill(ObsidianTheme.hairlineBorder)
                        .frame(width: CGFloat(split.width), height: CGFloat(split.height))
                        .offset(x: CGFloat(split.x), y: CGFloat(split.y))
                        .contentShape(Rectangle())
                        .onHover { hovering in
                            if hovering {
                                (split.axis == .horizontal ? NSCursor.resizeLeftRight : NSCursor.resizeUpDown).push()
                            } else {
                                NSCursor.pop()
                            }
                        }
                        .gesture(
                            DragGesture(coordinateSpace: .named("workspace-canvas"))
                                .onChanged { value in
                                    let ratio: Double
                                    if split.axis == .horizontal {
                                        ratio = (Double(value.location.x) - split.parentX) / max(1.0, split.parentWidth - PaneWorkspaceEngine.splitterThickness)
                                    } else {
                                        ratio = (Double(value.location.y) - split.parentY) / max(1.0, split.parentHeight - PaneWorkspaceEngine.splitterThickness)
                                    }
                                    workspace.setSplitRatio(splitId: split.splitId, newRatio: ratio)
                                }
                        )
                }
            }
            .coordinateSpace(name: "workspace-canvas")
        }
    }
}

private struct PaneContainerView: View {
    @ObservedObject var pane: DevicePaneViewModel
    let paneId: String
    let width: Double
    let height: Double
    let onFocus: () -> Void
    let onToggleMaximize: () -> Void
    let onClose: () -> Void
    let onUpdateAgent: () -> Void
    let onRepairAgent: () -> Void

    var body: some View {
        let contentH = max(1.0, height - PaneWorkspaceEngine.paneHeaderHeight)

        VStack(spacing: 0) {
            // Slim 22pt Obsidian Pane Header
            HStack(spacing: 6) {
                Circle()
                    .fill(pane.isDimmed ? ObsidianTheme.severityWarm : ObsidianTheme.severityNominal)
                    .frame(width: 6, height: 6)

                Text(pane.displayName)
                    .font(ObsidianTheme.monoFont(size: 10.5, weight: .semibold))
                    .foregroundColor(ObsidianTheme.primaryText)
                    .lineLimit(1)

                Text(pane.osTag)
                    .font(ObsidianTheme.monoFont(size: 9.5))
                    .foregroundColor(ObsidianTheme.mutedText)
                    .lineLimit(1)

                Spacer(minLength: 4)

                if pane.isUpdateAvailable {
                    Button(action: onUpdateAgent) {
                        Text("↑ UPDATE")
                            .font(ObsidianTheme.monoFont(size: 8.5, weight: .semibold))
                            .foregroundColor(ObsidianTheme.severityWarm)
                            .padding(.horizontal, 5)
                            .padding(.vertical, 1)
                            .background(ObsidianTheme.severityWarm.opacity(0.16))
                            .clipShape(RoundedRectangle(cornerRadius: 3, style: .continuous))
                            .overlay(RoundedRectangle(cornerRadius: 3).stroke(ObsidianTheme.severityWarm, lineWidth: 1))
                    }
                    .buttonStyle(.plain)
                    .help("Update remote tessel-agent via SSH")
                }

                if pane.needsRepair {
                    Button(action: onRepairAgent) {
                        Text("RE-PAIR")
                            .font(ObsidianTheme.monoFont(size: 8.5, weight: .semibold))
                            .foregroundColor(ObsidianTheme.severityHot)
                            .padding(.horizontal, 5)
                            .padding(.vertical, 1)
                            .background(ObsidianTheme.severityHot.opacity(0.16))
                            .clipShape(RoundedRectangle(cornerRadius: 3, style: .continuous))
                            .overlay(RoundedRectangle(cornerRadius: 3).stroke(ObsidianTheme.severityHot, lineWidth: 1))
                    }
                    .buttonStyle(.plain)
                    .help("Re-verify TLS fingerprint and pairing token")
                }

                Text(pane.statusBadgeText)
                    .font(ObsidianTheme.monoFont(size: 9.5, weight: .medium))
                    .foregroundColor(pane.isDimmed ? ObsidianTheme.severityWarm : ObsidianTheme.secondaryText)

                Button(action: onToggleMaximize) {
                    Text(pane.isMaximized ? "❐" : "□")
                        .font(ObsidianTheme.monoFont(size: 9.5))
                        .foregroundColor(ObsidianTheme.mutedText)
                        .frame(width: 18, height: 16)
                }
                .buttonStyle(.plain)
                .help("Maximize / Restore Pane (⌘E)")

                Button(action: onClose) {
                    Text("✕")
                        .font(ObsidianTheme.monoFont(size: 9.5))
                        .foregroundColor(ObsidianTheme.mutedText)
                        .frame(width: 18, height: 16)
                }
                .buttonStyle(.plain)
                .help("Close Pane (⌘W)")
            }
            .padding(.horizontal, 7)
            .frame(height: CGFloat(PaneWorkspaceEngine.paneHeaderHeight))
            .background(ObsidianTheme.secondarySurface)
            .overlay(alignment: .bottom) {
                Rectangle().fill(ObsidianTheme.hairlineBorder).frame(height: 1)
            }

            // Adaptive per-pane dashboard surface (automatically switches to MiniStrip when pane width < 380pt)
            Group {
                if pane.dashboard.isMiniStrip {
                    MiniStripView(viewModel: pane.dashboard)
                } else {
                    BentoGridView(viewModel: pane.dashboard)
                }
            }
            .opacity(pane.isDimmed ? 0.45 : 1.0)
            .frame(width: CGFloat(width), height: CGFloat(contentH))
        }
        .background(ObsidianTheme.canvas)
        .overlay(
            Rectangle()
                .stroke(pane.isFocused ? ObsidianTheme.severityNominal : ObsidianTheme.hairlineBorder, lineWidth: 1)
                .allowsHitTesting(false)
        )
        .contentShape(Rectangle())
        .simultaneousGesture(TapGesture().onEnded { onFocus() })
        .onAppear {
            pane.dashboard.updateViewportSize(width: width, height: contentH)
        }
        .onChange(of: width) { newW in
            pane.dashboard.updateViewportSize(width: newW, height: contentH)
        }
        .onChange(of: height) { newH in
            pane.dashboard.updateViewportSize(width: width, height: max(1.0, newH - PaneWorkspaceEngine.paneHeaderHeight))
        }
    }
}
