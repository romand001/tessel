import SwiftUI
import TesselCore

/// Zero-scroll `< 380pt` vertical HUD strip view mirroring Windows `MiniStripView.xaml`.
public struct MiniStripView: View {
    @ObservedObject public var viewModel: DashboardViewModel

    public init(viewModel: DashboardViewModel) {
        self.viewModel = viewModel
    }

    public var body: some View {
        GeometryReader { geo in
            BentoPackingLayout(includeNpu: viewModel.hasNpu, allowMiniStrip: true, visibleTiles: viewModel.visibleTiles) {
                // 1. CPU Strip + Core Bar Spectrum
                MiniStripCard(tooltip: viewModel.cpuTileTooltip) {
                    VStack(spacing: 3) {
                        HStack(spacing: 4) {
                            stripLabel("CPU")
                            Text(viewModel.cpuLoadText)
                                .font(ObsidianTheme.monoFont(size: 12, weight: .semibold))
                                .foregroundColor(ObsidianTheme.color(for: viewModel.cpuSeverity))
                            Spacer(minLength: 0)
                            Text(viewModel.cpuClockText)
                                .font(ObsidianTheme.monoFont(size: 10))
                                .foregroundColor(ObsidianTheme.secondaryText)
                            Text(viewModel.cpuTempText)
                                .font(ObsidianTheme.monoFont(size: 10.5))
                                .foregroundColor(ObsidianTheme.color(for: viewModel.cpuTempSeverity))
                        }
                        CoreSpectrumView(cores: viewModel.coreTiles)
                            .frame(minHeight: 10, maxHeight: .infinity)
                    }
                }
                .bentoTileId(.cpu)

                // 2. GPU Strip
                MiniStripCard(tooltip: viewModel.gpuTileTooltip) {
                    HStack(spacing: 4) {
                        stripLabel("GPU")
                        Text(viewModel.gpuUtilText)
                            .font(ObsidianTheme.monoFont(size: 12, weight: .semibold))
                            .foregroundColor(ObsidianTheme.color(for: viewModel.gpuSeverity))
                        Spacer(minLength: 0)
                        Text(viewModel.gpuVramText)
                            .font(ObsidianTheme.monoFont(size: 10))
                            .foregroundColor(ObsidianTheme.secondaryText)
                            .lineLimit(1)
                        Text(viewModel.gpuTempText)
                            .font(ObsidianTheme.monoFont(size: 10.5))
                            .foregroundColor(ObsidianTheme.color(for: viewModel.gpuTempSeverity))
                    }
                }
                .bentoTileId(.gpu)

                // 3. Memory Strip
                MiniStripCard(tooltip: viewModel.memoryTileTooltip) {
                    HStack(spacing: 4) {
                        stripLabel("MEM")
                        Text(viewModel.memoryPercentText)
                            .font(ObsidianTheme.monoFont(size: 12, weight: .semibold))
                            .foregroundColor(ObsidianTheme.color(for: viewModel.memorySeverity))
                        Spacer(minLength: 0)
                        Text(viewModel.memoryUsedTotalText)
                            .font(ObsidianTheme.monoFont(size: 10))
                            .foregroundColor(ObsidianTheme.secondaryText)
                            .lineLimit(1)
                    }
                }
                .bentoTileId(.memory)

                // 4. Unified Thermals & Power Strip
                MiniStripCard(tooltip: viewModel.thermalsPowerTileTooltip) {
                    HStack(spacing: 4) {
                        stripLabel("PWR")
                        Text(viewModel.peakTempText)
                            .font(ObsidianTheme.monoFont(size: 11.5, weight: .semibold))
                            .foregroundColor(ObsidianTheme.color(for: viewModel.peakTempSeverity))
                        Spacer(minLength: 0)
                        Text(viewModel.powerCpuText)
                            .font(ObsidianTheme.monoFont(size: 10))
                            .foregroundColor(ObsidianTheme.secondaryText)
                        Text(viewModel.fansSummaryText)
                            .font(ObsidianTheme.monoFont(size: 10))
                            .foregroundColor(ObsidianTheme.secondaryText)
                    }
                }
                .bentoTileId(.thermalsPower)

                // 5. Storage Strip
                MiniStripCard(tooltip: viewModel.storageTileTooltip) {
                    HStack(spacing: 4) {
                        stripLabel("DSK")
                        Text(viewModel.storageActiveText)
                            .font(ObsidianTheme.monoFont(size: 11.5, weight: .semibold))
                            .foregroundColor(ObsidianTheme.color(for: viewModel.storageSeverity))
                        Spacer(minLength: 0)
                        HStack(spacing: 2) {
                            Text("R").foregroundColor(ObsidianTheme.severityNominal)
                            Text(viewModel.storageReadText).foregroundColor(ObsidianTheme.secondaryText)
                            Text("· W").foregroundColor(ObsidianTheme.secondaryAccent)
                            Text(viewModel.storageWriteText).foregroundColor(ObsidianTheme.secondaryText)
                        }
                        .font(ObsidianTheme.monoFont(size: 10))
                        .lineLimit(1)
                        .minimumScaleFactor(0.65)
                    }
                }
                .bentoTileId(.storage)

                // 6. Network Strip
                MiniStripCard(tooltip: viewModel.networkTileTooltip) {
                    HStack(spacing: 4) {
                        stripLabel("NET")
                        Spacer(minLength: 0)
                        HStack(spacing: 2) {
                            Text("↓").foregroundColor(ObsidianTheme.severityNominal)
                            Text(viewModel.networkDownloadText).foregroundColor(ObsidianTheme.secondaryText)
                            Text("· ↑").foregroundColor(ObsidianTheme.emeraldAccent)
                            Text(viewModel.networkUploadText).foregroundColor(ObsidianTheme.secondaryText)
                        }
                        .font(ObsidianTheme.monoFont(size: 10))
                        .lineLimit(1)
                        .minimumScaleFactor(0.65)
                    }
                }
                .bentoTileId(.network)

                // 7. Dynamic NPU Strip
                MiniStripCard(tooltip: viewModel.npuTileTooltip) {
                    HStack(spacing: 4) {
                        stripLabel("NPU")
                        Text(viewModel.npuUtilText)
                            .font(ObsidianTheme.monoFont(size: 12, weight: .semibold))
                            .foregroundColor(ObsidianTheme.color(for: viewModel.npuSeverity))
                        Spacer(minLength: 0)
                        Text(viewModel.npuName)
                            .font(ObsidianTheme.monoFont(size: 10))
                            .foregroundColor(ObsidianTheme.secondaryText)
                            .lineLimit(1)
                    }
                }
                .bentoTileId(.npu)
                .opacity(viewModel.hasNpu ? 1 : 0)
            }
            .padding(2)
            .clipped()
            .onAppear {
                viewModel.updateContentSurfaceSize(width: Double(geo.size.width), height: Double(geo.size.height))
            }
            .onChange(of: geo.size) { newSize in
                viewModel.updateContentSurfaceSize(width: Double(newSize.width), height: Double(newSize.height))
            }
        }
    }

    private func stripLabel(_ text: String) -> some View {
        Text(text)
            .font(ObsidianTheme.uiFont(size: 10, weight: .semibold))
            .foregroundColor(ObsidianTheme.mutedText)
            .frame(width: 28, alignment: .leading)
    }
}
