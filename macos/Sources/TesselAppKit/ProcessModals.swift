import SwiftUI
import TesselCore

/// Searchable keyboard-first Process Picker overlay (`Cmd+P`) mirroring Windows `ProcessPickerModal.xaml`.
public struct ProcessPickerModal: View {
    @ObservedObject public var viewModel: ProcessPickerViewModel
    public let onSelectPid: (Int) -> Void
    public let onClose: () -> Void
    @FocusState private var searchFocused: Bool

    public init(
        viewModel: ProcessPickerViewModel,
        onSelectPid: @escaping (Int) -> Void,
        onClose: @escaping () -> Void
    ) {
        self.viewModel = viewModel
        self.onSelectPid = onSelectPid
        self.onClose = onClose
    }

    public var body: some View {
        ZStack(alignment: .top) {
            ObsidianTheme.modalScrim
                .ignoresSafeArea()
                .onTapGesture { onClose() }

            VStack(spacing: 0) {
                // Search Bar
                HStack(spacing: 10) {
                    ZStack(alignment: .leading) {
                        if viewModel.searchQuery.isEmpty {
                            Text("Filter processes by name or PID...")
                                .font(ObsidianTheme.monoFont(size: 12.5))
                                .foregroundColor(ObsidianTheme.mutedText)
                                .padding(.leading, 8)
                        }
                        TextField("", text: $viewModel.searchQuery)
                            .textFieldStyle(.plain)
                            .font(ObsidianTheme.monoFont(size: 12.5))
                            .foregroundColor(ObsidianTheme.primaryText)
                            .padding(.horizontal, 8)
                            .padding(.vertical, 6)
                            .focused($searchFocused)
                            .onSubmit {
                                if let pid = viewModel.selectedPid {
                                    onSelectPid(pid)
                                }
                            }
                    }
                    .background(ObsidianTheme.canvas)
                    .clipShape(RoundedRectangle(cornerRadius: 4, style: .continuous))
                    .overlay(
                        RoundedRectangle(cornerRadius: 4, style: .continuous)
                            .stroke(ObsidianTheme.hairlineBorder, lineWidth: 1)
                    )

                    if viewModel.hasTargetDeviceLabel {
                        Text(viewModel.targetDeviceBadgeText)
                            .font(ObsidianTheme.monoFont(size: 10, weight: .semibold))
                            .foregroundColor(ObsidianTheme.severityNominal)
                            .padding(.horizontal, 6)
                            .padding(.vertical, 2)
                            .background(ObsidianTheme.severityNominal.opacity(0.14))
                            .clipShape(RoundedRectangle(cornerRadius: 3, style: .continuous))
                            .overlay(
                                RoundedRectangle(cornerRadius: 3, style: .continuous)
                                    .stroke(ObsidianTheme.severityNominal, lineWidth: 1)
                            )
                    }

                    Text("\(viewModel.filteredCount)/\(viewModel.totalProcessCount)")
                        .font(ObsidianTheme.monoFont(size: 11))
                        .foregroundColor(ObsidianTheme.mutedText)
                }
                .padding(.horizontal, 12)
                .padding(.vertical, 10)
                .overlay(alignment: .bottom) {
                    Rectangle().fill(ObsidianTheme.hairlineBorder).frame(height: 1)
                }

                // Sortable Column Header Bar (matches Alt/Option+Left/Right cycle order)
                HStack(spacing: 6) {
                    sortHeaderButton(.name, alignment: .leading)
                        .frame(maxWidth: .infinity, alignment: .leading)
                    sortHeaderButton(.cpu, alignment: .trailing)
                        .frame(width: 66, alignment: .trailing)
                    sortHeaderButton(.memory, alignment: .trailing)
                        .frame(width: 74, alignment: .trailing)
                    sortHeaderButton(.gpu, alignment: .trailing)
                        .frame(width: 64, alignment: .trailing)
                    sortHeaderButton(.disk, alignment: .trailing)
                        .frame(width: 82, alignment: .trailing)
                    sortHeaderButton(.pid, alignment: .trailing)
                        .frame(width: 64, alignment: .trailing)
                }
                .padding(.horizontal, 12)
                .padding(.vertical, 6)
                .background(ObsidianTheme.secondarySurface)
                .overlay(alignment: .bottom) {
                    Rectangle().fill(ObsidianTheme.hairlineBorder).frame(height: 1)
                }

                // Virtualized Process List
                ScrollViewReader { proxy in
                    ScrollView(.vertical) {
                        LazyVStack(spacing: 2) {
                            ForEach(viewModel.filteredProcesses) { row in
                                let selected = viewModel.selectedPid == row.pid
                                HStack(spacing: 6) {
                                    Text(row.name)
                                        .font(ObsidianTheme.uiFont(size: 12.5))
                                        .foregroundColor(ObsidianTheme.primaryText)
                                        .lineLimit(1)
                                        .truncationMode(.tail)
                                        .frame(maxWidth: .infinity, alignment: .leading)
                                    Text(row.cpuText)
                                        .font(ObsidianTheme.monoFont(size: 11.5, weight: .semibold))
                                        .foregroundColor(ObsidianTheme.color(for: row.cpuSeverity))
                                        .frame(width: 66, alignment: .trailing)
                                    Text(row.memoryText)
                                        .font(ObsidianTheme.monoFont(size: 11.5))
                                        .foregroundColor(ObsidianTheme.secondaryText)
                                        .frame(width: 74, alignment: .trailing)
                                    Text(row.gpuText)
                                        .font(ObsidianTheme.monoFont(size: 11.5))
                                        .foregroundColor(ObsidianTheme.secondaryText)
                                        .frame(width: 64, alignment: .trailing)
                                    Text(row.diskText)
                                        .font(ObsidianTheme.monoFont(size: 11.5))
                                        .foregroundColor(ObsidianTheme.secondaryText)
                                        .frame(width: 82, alignment: .trailing)
                                    Text(row.pidText)
                                        .font(ObsidianTheme.monoFont(size: 11.5))
                                        .foregroundColor(ObsidianTheme.mutedText)
                                        .frame(width: 64, alignment: .trailing)
                                }
                                .padding(.horizontal, 8)
                                .padding(.vertical, 6)
                                .background(selected ? ObsidianTheme.elevatedSurface : Color.clear)
                                .clipShape(RoundedRectangle(cornerRadius: 4, style: .continuous))
                                .overlay(alignment: .leading) {
                                    if selected {
                                        Rectangle()
                                            .fill(ObsidianTheme.severityNominal)
                                            .frame(width: 2)
                                    }
                                }
                                .contentShape(Rectangle())
                                .id(row.pid)
                                .onTapGesture {
                                    viewModel.selectedPid = row.pid
                                    onSelectPid(row.pid)
                                }
                            }
                        }
                        .padding(4)
                    }
                    .frame(maxHeight: 420)
                    .onChange(of: viewModel.selectedPid) { newPid in
                        if let pid = newPid {
                            proxy.scrollTo(pid, anchor: .center)
                        }
                    }
                }

                // Footer Hints
                HStack {
                    Text("⌥←/→ Sort  •  ↑/↓ Select  •  Enter Detail")
                        .font(ObsidianTheme.monoFont(size: 10.5))
                        .foregroundColor(ObsidianTheme.mutedText)
                    Spacer()
                    Text("Esc / ⌘W Close")
                        .font(ObsidianTheme.monoFont(size: 10.5))
                        .foregroundColor(ObsidianTheme.mutedText)
                }
                .padding(.horizontal, 12)
                .padding(.vertical, 7)
                .background(ObsidianTheme.canvas)
                .overlay(alignment: .top) {
                    Rectangle().fill(ObsidianTheme.hairlineBorder).frame(height: 1)
                }
            }
            .frame(maxWidth: 760)
            .background(ObsidianTheme.cardSurface)
            .clipShape(RoundedRectangle(cornerRadius: 8, style: .continuous))
            .overlay(
                RoundedRectangle(cornerRadius: 8, style: .continuous)
                    .stroke(ObsidianTheme.activeBorder, lineWidth: 1)
            )
            .padding(.top, 38)
            .padding(.horizontal, 16)
        }
        .onAppear {
            DispatchQueue.main.async {
                searchFocused = true
            }
        }
    }

    @ViewBuilder
    private func sortHeaderButton(_ column: ProcessSortColumn, alignment: Alignment) -> some View {
        let isActive = viewModel.sortColumn == column
        let arrow = ProcessQueryEngine.isDescendingByDefault(column) ? "▼" : "▲"
        let title = isActive ? "\(ProcessQueryEngine.columnLabel(column)) \(arrow)" : ProcessQueryEngine.columnLabel(column)

        Button(action: { viewModel.setSortColumn(column) }) {
            Text(title)
                .font(ObsidianTheme.monoFont(size: 10.5, weight: .semibold))
                .foregroundColor(isActive ? ObsidianTheme.severityNominal : ObsidianTheme.mutedText)
        }
        .buttonStyle(.plain)
        .frame(alignment: alignment)
    }
}

/// Live read-only Process Detail modal (`Enter`) mirroring Windows `ProcessDetailModal.xaml`.
public struct ProcessDetailModal: View {
    @ObservedObject public var viewModel: ProcessDetailViewModel
    public let onClose: () -> Void

    public init(viewModel: ProcessDetailViewModel, onClose: @escaping () -> Void) {
        self.viewModel = viewModel
        self.onClose = onClose
    }

    public var body: some View {
        ZStack(alignment: .top) {
            ObsidianTheme.modalScrim
                .ignoresSafeArea()
                .onTapGesture { onClose() }

            VStack(spacing: 0) {
                // Header
                HStack(alignment: .center) {
                    VStack(alignment: .leading, spacing: 3) {
                        if !viewModel.targetDeviceName.isEmpty {
                            Text("PROCESSES · \(viewModel.targetDeviceName)")
                                .font(ObsidianTheme.monoFont(size: 9.5, weight: .semibold))
                                .foregroundColor(ObsidianTheme.severityNominal)
                                .padding(.horizontal, 6)
                                .padding(.vertical, 2)
                                .background(ObsidianTheme.severityNominal.opacity(0.14))
                                .clipShape(RoundedRectangle(cornerRadius: 3, style: .continuous))
                                .overlay(RoundedRectangle(cornerRadius: 3).stroke(ObsidianTheme.severityNominal, lineWidth: 1))
                        }
                        Text(viewModel.name)
                            .font(ObsidianTheme.uiFont(size: 15, weight: .semibold))
                            .foregroundColor(ObsidianTheme.primaryText)
                            .lineLimit(1)
                        Text("PID \(viewModel.pidText)  •  Parent PID \(viewModel.parentPidText)")
                            .font(ObsidianTheme.monoFont(size: 11.5))
                            .foregroundColor(ObsidianTheme.mutedText)
                    }
                    Spacer()

                    let badgeColor = viewModel.isExited ? ObsidianTheme.severityHot : ObsidianTheme.severityNominal
                    Text(viewModel.statusText)
                        .font(ObsidianTheme.monoFont(size: 10.5, weight: .semibold))
                        .foregroundColor(badgeColor)
                        .padding(.horizontal, 8)
                        .padding(.vertical, 3)
                        .background(badgeColor.opacity(0.15))
                        .clipShape(RoundedRectangle(cornerRadius: 4, style: .continuous))
                        .overlay(
                            RoundedRectangle(cornerRadius: 4, style: .continuous)
                                .stroke(badgeColor, lineWidth: 1)
                        )
                }
                .padding(.horizontal, 14)
                .padding(.vertical, 12)
                .overlay(alignment: .bottom) {
                    Rectangle().fill(ObsidianTheme.hairlineBorder).frame(height: 1)
                }

                // 2x4 Live Metrics Grid
                LazyVGrid(columns: [GridItem(.flexible(), spacing: 10), GridItem(.flexible(), spacing: 10)], spacing: 8) {
                    metricBox(label: "CPU %", value: viewModel.cpuText, fontSize: 18, color: ObsidianTheme.color(for: viewModel.cpuSeverity))
                    metricBox(label: "GPU %", value: viewModel.gpuText, fontSize: 18, color: ObsidianTheme.primaryText)
                    metricBox(label: "WORKING SET", value: viewModel.workingSetText, fontSize: 15, color: ObsidianTheme.primaryText)
                    metricBox(label: "PRIVATE RAM", value: viewModel.privateRamText, fontSize: 15, color: ObsidianTheme.primaryText)
                    metricBox(label: "DISK I/O", value: viewModel.diskIoText, fontSize: 15, color: ObsidianTheme.primaryText)
                    metricBox(label: "UPTIME", value: viewModel.uptimeText, fontSize: 15, color: ObsidianTheme.primaryText)
                    metricBox(label: "THREADS", value: viewModel.threadCountText, fontSize: 15, color: ObsidianTheme.primaryText)
                    metricBox(label: "HANDLES", value: viewModel.handleCountText, fontSize: 15, color: ObsidianTheme.primaryText)
                }
                .padding(.horizontal, 14)
                .padding(.vertical, 12)

                // Footer Hints (Strictly Read-Only)
                HStack {
                    Text("Read-Only  •  ⌘P Picker")
                        .font(ObsidianTheme.monoFont(size: 10.5))
                        .foregroundColor(ObsidianTheme.mutedText)
                    Spacer()
                    Text("Esc / ⌘W Close")
                        .font(ObsidianTheme.monoFont(size: 10.5))
                        .foregroundColor(ObsidianTheme.mutedText)
                }
                .padding(.horizontal, 14)
                .padding(.vertical, 7)
                .background(ObsidianTheme.canvas)
                .overlay(alignment: .top) {
                    Rectangle().fill(ObsidianTheme.hairlineBorder).frame(height: 1)
                }
            }
            .frame(maxWidth: 560)
            .background(ObsidianTheme.cardSurface)
            .clipShape(RoundedRectangle(cornerRadius: 8, style: .continuous))
            .overlay(
                RoundedRectangle(cornerRadius: 8, style: .continuous)
                    .stroke(ObsidianTheme.activeBorder, lineWidth: 1)
            )
            .padding(.top, 44)
            .padding(.horizontal, 16)
        }
    }

    private func metricBox(label: String, value: String, fontSize: CGFloat, color: Color) -> some View {
        VStack(alignment: .leading, spacing: 2) {
            Text(label)
                .font(ObsidianTheme.uiFont(size: 10, weight: .semibold))
                .foregroundColor(ObsidianTheme.mutedText)
            Text(value)
                .font(ObsidianTheme.monoFont(size: fontSize, weight: .semibold))
                .monospacedDigit()
                .foregroundColor(color)
                .lineLimit(1)
        }
        .frame(maxWidth: .infinity, alignment: .leading)
        .padding(.horizontal, 10)
        .padding(.vertical, 8)
        .background(ObsidianTheme.canvas)
        .clipShape(RoundedRectangle(cornerRadius: 5, style: .continuous))
        .overlay(
            RoundedRectangle(cornerRadius: 5, style: .continuous)
                .stroke(ObsidianTheme.hairlineBorder, lineWidth: 1)
        )
    }
}
