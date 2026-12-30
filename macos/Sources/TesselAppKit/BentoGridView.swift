import SwiftUI
import TesselCore

/// Full zero-scroll adaptive Bento Grid dashboard mirroring Windows `BentoGridView.xaml`.
public struct BentoGridView: View {
    @ObservedObject public var viewModel: DashboardViewModel

    public init(viewModel: DashboardViewModel) {
        self.viewModel = viewModel
    }

    public var body: some View {
        GeometryReader { geo in
            BentoPackingLayout(includeNpu: viewModel.hasNpu, allowMiniStrip: false, visibleTiles: viewModel.visibleTiles) {
                cpuCard
                    .bentoTileId(.cpu)
                gpuCard
                    .bentoTileId(.gpu)
                memoryCard
                    .bentoTileId(.memory)
                thermalsPowerCard
                    .bentoTileId(.thermalsPower)
                storageCard
                    .bentoTileId(.storage)
                networkCard
                    .bentoTileId(.network)
                npuCard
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

    // MARK: - 1. CPU + Silicon Die Heatmap Card
    private var cpuCard: some View {
        BentoCard(tileId: .cpu, disposition: viewModel.layoutDisposition, tooltip: viewModel.cpuTileTooltip) { tier in
            VStack(alignment: .leading, spacing: 4) {
                HStack(spacing: 6) {
                    Text("CPU")
                        .font(ObsidianTheme.uiFont(size: 11, weight: .semibold))
                        .foregroundColor(ObsidianTheme.mutedText)
                    if tier == .full {
                        Text(viewModel.cpuName)
                            .font(ObsidianTheme.uiFont(size: 11.5))
                            .foregroundColor(ObsidianTheme.secondaryText)
                            .lineLimit(1)
                            .truncationMode(.tail)
                    }
                    Spacer(minLength: 0)
                    if tier != .micro {
                        Text(viewModel.coreCountSummary)
                            .font(ObsidianTheme.monoFont(size: 10.5))
                            .foregroundColor(ObsidianTheme.mutedText)
                            .lineLimit(1)
                    }
                }

                HStack(alignment: .center, spacing: 10) {
                    VStack(alignment: .leading, spacing: 2) {
                        Text(viewModel.cpuLoadText)
                            .font(ObsidianTheme.monoFont(size: 24, weight: .semibold))
                            .monospacedDigit()
                            .foregroundColor(ObsidianTheme.color(for: viewModel.cpuSeverity))
                            .lineLimit(1)
                            .minimumScaleFactor(0.6)

                        if tier != .micro {
                            HStack(spacing: 8) {
                                Text(viewModel.cpuClockText)
                                    .font(ObsidianTheme.monoFont(size: 11))
                                    .foregroundColor(ObsidianTheme.secondaryText)
                                Text(viewModel.cpuTempText)
                                    .font(ObsidianTheme.monoFont(size: 11))
                                    .foregroundColor(ObsidianTheme.color(for: viewModel.cpuTempSeverity))
                                if tier == .full {
                                    Text(viewModel.cpuPowerText)
                                        .font(ObsidianTheme.monoFont(size: 11))
                                        .foregroundColor(ObsidianTheme.secondaryText)
                                }
                            }
                            .lineLimit(1)
                        }
                    }

                    if tier == .full {
                        sparklineFrame {
                            SparklineView(
                                values: viewModel.cpuHistory,
                                strokeColor: ObsidianTheme.color(for: viewModel.cpuSeverity),
                                fillColor: ObsidianTheme.fillColor(for: viewModel.cpuSeverity),
                                strokeWidth: 1.5,
                                minimum: 0,
                                maximum: 100,
                                showAreaFill: viewModel.showSparklineFill
                            )
                        }
                        .frame(height: 42)
                    }
                }

                CoreMatrixView(
                    cores: viewModel.coreTiles,
                    coreDisplayMode: viewModel.coreDisplayMode,
                    hasDistinctLogicalThreads: viewModel.hasDistinctLogicalThreads,
                    tier: tier,
                    onSelectMode: { viewModel.setCoreDisplayMode($0) }
                )
                .frame(maxWidth: .infinity, maxHeight: .infinity)
            }
        }
    }

    // MARK: - 2. GPU Card
    private var gpuCard: some View {
        BentoCard(tileId: .gpu, disposition: viewModel.layoutDisposition, tooltip: viewModel.gpuTileTooltip) { tier in
            VStack(alignment: .leading, spacing: 4) {
                HStack(spacing: 6) {
                    Text("GPU")
                        .font(ObsidianTheme.uiFont(size: 11, weight: .semibold))
                        .foregroundColor(ObsidianTheme.mutedText)
                    Spacer(minLength: 0)
                    if tier == .full {
                        Text(viewModel.gpuName)
                            .font(ObsidianTheme.uiFont(size: 11))
                            .foregroundColor(ObsidianTheme.secondaryText)
                            .lineLimit(1)
                            .truncationMode(.tail)
                    }
                }

                HStack(alignment: .center, spacing: 6) {
                    Text(viewModel.gpuUtilText)
                        .font(ObsidianTheme.monoFont(size: 24, weight: .semibold))
                        .monospacedDigit()
                        .foregroundColor(ObsidianTheme.color(for: viewModel.gpuSeverity))
                        .lineLimit(1)
                        .minimumScaleFactor(0.55)
                    Spacer(minLength: 0)
                    VStack(alignment: .trailing, spacing: 1) {
                        Text(viewModel.gpuTempText)
                            .font(ObsidianTheme.monoFont(size: 12.5, weight: .semibold))
                            .monospacedDigit()
                            .foregroundColor(ObsidianTheme.color(for: viewModel.gpuTempSeverity))
                            .lineLimit(1)
                        if tier == .full {
                            Text(viewModel.gpuClockText)
                                .font(ObsidianTheme.monoFont(size: 10.5))
                                .foregroundColor(ObsidianTheme.secondaryText)
                                .lineLimit(1)
                        }
                    }
                }

                sparklineFrame {
                    SparklineView(
                        values: viewModel.gpuHistory,
                        strokeColor: ObsidianTheme.color(for: viewModel.gpuSeverity),
                        fillColor: ObsidianTheme.fillColor(for: viewModel.gpuSeverity),
                        strokeWidth: 1.5,
                        minimum: 0,
                        maximum: 100,
                        showAreaFill: viewModel.showSparklineFill
                    )
                }
                .frame(minHeight: 16, maxHeight: .infinity)

                if tier != .micro {
                    VStack(spacing: 2) {
                        keyValueRow("VRAM", viewModel.gpuVramText)
                        if tier == .full {
                            keyValueRow("Shared", viewModel.gpuSharedMemText)
                            keyValueRow("Hotspot", viewModel.gpuHotspotTempText)
                        }
                        keyValueRow("Power", viewModel.gpuPowerText)
                    }
                    .padding(.top, 2)
                }
            }
        }
    }

    // MARK: - 3. Memory Card
    private var memoryCard: some View {
        BentoCard(tileId: .memory, disposition: viewModel.layoutDisposition, tooltip: viewModel.memoryTileTooltip) { tier in
            VStack(alignment: .leading, spacing: 4) {
                HStack(spacing: 6) {
                    Text(tier == .micro ? "MEM" : "MEMORY")
                        .font(ObsidianTheme.uiFont(size: 11, weight: .semibold))
                        .foregroundColor(ObsidianTheme.mutedText)
                    Spacer(minLength: 0)
                    if tier != .micro {
                        Text(viewModel.memoryUsedTotalText)
                            .font(ObsidianTheme.monoFont(size: 10.5))
                            .foregroundColor(ObsidianTheme.secondaryText)
                            .lineLimit(1)
                    }
                }

                HStack(alignment: .center, spacing: 6) {
                    VStack(alignment: .leading, spacing: 1) {
                        Text(viewModel.memoryPercentText)
                            .font(ObsidianTheme.monoFont(size: 24, weight: .semibold))
                            .monospacedDigit()
                            .foregroundColor(ObsidianTheme.color(for: viewModel.memorySeverity))
                            .lineLimit(1)
                            .minimumScaleFactor(0.55)
                        if tier == .micro {
                            Text(viewModel.memoryUsedTotalText)
                                .font(ObsidianTheme.monoFont(size: 10))
                                .foregroundColor(ObsidianTheme.secondaryText)
                                .lineLimit(1)
                                .minimumScaleFactor(0.6)
                        }
                    }
                    Spacer(minLength: 0)
                    if tier == .full {
                        VStack(alignment: .trailing, spacing: 1) {
                            Text("Available")
                                .font(ObsidianTheme.uiFont(size: 10, weight: .semibold))
                                .foregroundColor(ObsidianTheme.mutedText)
                            Text(viewModel.memoryAvailableText)
                                .font(ObsidianTheme.monoFont(size: 12))
                                .foregroundColor(ObsidianTheme.secondaryText)
                                .lineLimit(1)
                        }
                    }
                }

                sparklineFrame {
                    SparklineView(
                        values: viewModel.memoryHistory,
                        strokeColor: ObsidianTheme.color(for: viewModel.memorySeverity),
                        fillColor: ObsidianTheme.fillColor(for: viewModel.memorySeverity),
                        strokeWidth: 1.5,
                        minimum: 0,
                        maximum: 100,
                        showAreaFill: viewModel.showSparklineFill
                    )
                }
                .frame(minHeight: 16, maxHeight: .infinity)

                if tier != .micro {
                    VStack(spacing: 3) {
                        keyValueRow("Committed", viewModel.memoryCommittedText)
                        if tier == .full {
                            keyValueRow("Cached", viewModel.memoryCachedText)
                        }
                    }
                    .padding(.top, 2)
                }
            }
        }
    }

    // MARK: - 4. Unified Thermals & Power Card
    private var thermalsPowerCard: some View {
        BentoCard(tileId: .thermalsPower, disposition: viewModel.layoutDisposition, tooltip: viewModel.thermalsPowerTileTooltip) { tier in
            VStack(alignment: .leading, spacing: 4) {
                HStack(spacing: 6) {
                    Text(tier == .micro ? "THERM/PWR" : "THERMALS & POWER")
                        .font(ObsidianTheme.uiFont(size: 11, weight: .semibold))
                        .foregroundColor(ObsidianTheme.mutedText)
                        .lineLimit(1)
                        .minimumScaleFactor(0.75)
                    Spacer(minLength: 0)
                    HStack(spacing: 2) {
                        if tier != .micro {
                            Text("Peak")
                                .font(ObsidianTheme.uiFont(size: 10.5, weight: .semibold))
                                .foregroundColor(ObsidianTheme.mutedText)
                        }
                        Text(viewModel.peakTempText)
                            .font(ObsidianTheme.monoFont(size: 12, weight: .semibold))
                            .monospacedDigit()
                            .foregroundColor(ObsidianTheme.color(for: viewModel.peakTempSeverity))
                    }
                }

                if tier != .micro {
                    HStack(spacing: 6) {
                        wattColumn(label: "CPU", value: viewModel.powerCpuText)
                        wattColumn(label: "GPU", value: viewModel.powerGpuText)
                        wattColumn(label: "SYS", value: viewModel.powerTotalText)
                    }
                } else {
                    Text(viewModel.thermalsPowerMicroWattText)
                        .font(ObsidianTheme.monoFont(size: 11, weight: .semibold))
                        .foregroundColor(ObsidianTheme.secondaryText)
                        .lineLimit(1)
                }

                // Thermal Intensity Bars
                if tier != .micro {
                    VStack(alignment: .leading, spacing: 4) {
                        if viewModel.temperatures.isEmpty {
                            Text("No thermal sensors exposed (—)")
                                .font(ObsidianTheme.uiFont(size: 10.5, weight: .semibold))
                                .foregroundColor(ObsidianTheme.mutedText)
                                .frame(maxWidth: .infinity, maxHeight: .infinity, alignment: .leading)
                        } else {
                            ForEach(viewModel.temperatures.prefix(4)) { temp in
                                VStack(spacing: 2) {
                                    HStack(spacing: 4) {
                                        Text("\(temp.source) • \(temp.label)")
                                            .font(ObsidianTheme.uiFont(size: 10.5))
                                            .foregroundColor(ObsidianTheme.secondaryText)
                                            .lineLimit(1)
                                            .truncationMode(.tail)
                                        Spacer(minLength: 0)
                                        Text(temp.tempText)
                                            .font(ObsidianTheme.monoFont(size: 10.5, weight: .semibold))
                                            .foregroundColor(ObsidianTheme.color(for: temp.severity))
                                    }
                                    thermalBar(ratio: temp.thermalBarRatio, severity: temp.severity, height: 4)
                                }
                            }
                        }
                    }
                    .frame(maxWidth: .infinity, maxHeight: .infinity, alignment: .topLeading)
                    .clipped()
                } else {
                    thermalBar(ratio: viewModel.peakTempBarRatio, severity: viewModel.peakTempSeverity, height: 7)
                        .frame(maxWidth: .infinity, maxHeight: .infinity, alignment: .center)
                }

                if tier != .micro {
                    VStack(spacing: 2) {
                        if tier == .full && !viewModel.fans.isEmpty {
                            ForEach(viewModel.fans.prefix(2)) { fan in
                                keyValueRow(fan.name, fan.rpmText)
                            }
                        } else {
                            keyValueRow("Fans", viewModel.fansSummaryText)
                        }
                        keyValueRow("Battery", viewModel.batterySummaryText)
                    }
                }
            }
        }
    }

    // MARK: - 5. Storage Card
    private var storageCard: some View {
        BentoCard(tileId: .storage, disposition: viewModel.layoutDisposition, tooltip: viewModel.storageTileTooltip) { tier in
            VStack(alignment: .leading, spacing: 4) {
                HStack(spacing: 6) {
                    Text(tier == .micro ? "DSK" : "STORAGE")
                        .font(ObsidianTheme.uiFont(size: 11, weight: .semibold))
                        .foregroundColor(ObsidianTheme.mutedText)
                    Spacer(minLength: 0)
                    if tier != .micro {
                        HStack(spacing: 3) {
                            Text("Active")
                                .font(ObsidianTheme.uiFont(size: 10.5, weight: .semibold))
                                .foregroundColor(ObsidianTheme.mutedText)
                            Text(viewModel.storageActiveText)
                                .font(ObsidianTheme.monoFont(size: 11.5, weight: .semibold))
                                .foregroundColor(ObsidianTheme.color(for: viewModel.storageSeverity))
                        }
                    }
                }

                HStack(spacing: 6) {
                    VStack(alignment: .leading, spacing: 1) {
                        Text("READ")
                            .font(ObsidianTheme.uiFont(size: 9.5, weight: .semibold))
                            .foregroundColor(ObsidianTheme.severityNominal)
                        Text(viewModel.storageReadText)
                            .font(ObsidianTheme.monoFont(size: 12.5, weight: .semibold))
                            .foregroundColor(ObsidianTheme.primaryText)
                            .lineLimit(1)
                            .minimumScaleFactor(0.6)
                    }
                    .frame(maxWidth: .infinity, alignment: .leading)

                    VStack(alignment: .leading, spacing: 1) {
                        Text("WRITE")
                            .font(ObsidianTheme.uiFont(size: 9.5, weight: .semibold))
                            .foregroundColor(ObsidianTheme.secondaryAccent)
                        Text(viewModel.storageWriteText)
                            .font(ObsidianTheme.monoFont(size: 12.5, weight: .semibold))
                            .foregroundColor(ObsidianTheme.primaryText)
                            .lineLimit(1)
                            .minimumScaleFactor(0.6)
                    }
                    .frame(maxWidth: .infinity, alignment: .leading)
                }

                sparklineFrame {
                    ZStack {
                        SparklineView(
                            values: viewModel.storageReadHistory,
                            strokeColor: ObsidianTheme.severityNominal,
                            fillColor: ObsidianTheme.nominalFill,
                            strokeWidth: 1.4,
                            autoScale: true,
                            autoScaleFloor: 1_048_576,
                            showAreaFill: viewModel.showSparklineFill
                        )
                        SparklineView(
                            values: viewModel.storageWriteHistory,
                            strokeColor: ObsidianTheme.secondaryAccent,
                            fillColor: ObsidianTheme.secondaryAccentFill,
                            strokeWidth: 1.3,
                            autoScale: true,
                            autoScaleFloor: 1_048_576,
                            showAreaFill: viewModel.showSparklineFill
                        )
                    }
                }
                .frame(minHeight: 16, maxHeight: .infinity)

                if tier == .full && !viewModel.storageDrives.isEmpty {
                    VStack(spacing: 3) {
                        ForEach(viewModel.storageDrives.prefix(2)) { drive in
                            HStack(spacing: 6) {
                                Text(drive.name)
                                    .font(ObsidianTheme.uiFont(size: 11))
                                    .foregroundColor(ObsidianTheme.secondaryText)
                                    .lineLimit(1)
                                    .truncationMode(.tail)
                                Spacer(minLength: 0)
                                Text(drive.activeText)
                                    .font(ObsidianTheme.monoFont(size: 10.5))
                                    .foregroundColor(ObsidianTheme.mutedText)
                                Text(drive.tempText)
                                    .font(ObsidianTheme.monoFont(size: 10.5))
                                    .foregroundColor(ObsidianTheme.color(for: drive.tempSeverity))
                            }
                        }
                    }
                }
            }
        }
    }

    // MARK: - 6. Network Card
    private var networkCard: some View {
        BentoCard(tileId: .network, disposition: viewModel.layoutDisposition, tooltip: viewModel.networkTileTooltip) { tier in
            VStack(alignment: .leading, spacing: 4) {
                HStack(spacing: 6) {
                    Text(tier == .micro ? "NET" : "NETWORK")
                        .font(ObsidianTheme.uiFont(size: 11, weight: .semibold))
                        .foregroundColor(ObsidianTheme.mutedText)
                    Spacer(minLength: 0)
                    if tier != .micro {
                        Text(viewModel.networkStatusText)
                            .font(ObsidianTheme.monoFont(size: 10.5))
                            .foregroundColor(ObsidianTheme.severityNominal)
                    }
                }

                HStack(spacing: 6) {
                    VStack(alignment: .leading, spacing: 1) {
                        Text("DOWN")
                            .font(ObsidianTheme.uiFont(size: 9.5, weight: .semibold))
                            .foregroundColor(ObsidianTheme.severityNominal)
                        Text(viewModel.networkDownloadText)
                            .font(ObsidianTheme.monoFont(size: 12.5, weight: .semibold))
                            .foregroundColor(ObsidianTheme.primaryText)
                            .lineLimit(1)
                            .minimumScaleFactor(0.6)
                    }
                    .frame(maxWidth: .infinity, alignment: .leading)

                    VStack(alignment: .leading, spacing: 1) {
                        Text("UP")
                            .font(ObsidianTheme.uiFont(size: 9.5, weight: .semibold))
                            .foregroundColor(ObsidianTheme.emeraldAccent)
                        Text(viewModel.networkUploadText)
                            .font(ObsidianTheme.monoFont(size: 12.5, weight: .semibold))
                            .foregroundColor(ObsidianTheme.primaryText)
                            .lineLimit(1)
                            .minimumScaleFactor(0.6)
                    }
                    .frame(maxWidth: .infinity, alignment: .leading)
                }

                sparklineFrame {
                    ZStack {
                        SparklineView(
                            values: viewModel.networkDownloadHistory,
                            strokeColor: ObsidianTheme.severityNominal,
                            fillColor: ObsidianTheme.nominalFill,
                            strokeWidth: 1.4,
                            autoScale: true,
                            autoScaleFloor: 131_072,
                            showAreaFill: viewModel.showSparklineFill
                        )
                        SparklineView(
                            values: viewModel.networkUploadHistory,
                            strokeColor: ObsidianTheme.emeraldAccent,
                            fillColor: ObsidianTheme.emeraldFill,
                            strokeWidth: 1.3,
                            autoScale: true,
                            autoScaleFloor: 131_072,
                            showAreaFill: viewModel.showSparklineFill
                        )
                    }
                }
                .frame(minHeight: 16, maxHeight: .infinity)

                if tier != .micro {
                    VStack(spacing: 3) {
                        keyValueRow("Adapter", viewModel.networkAdapterName)
                        if tier == .full {
                            keyValueRow("Link", viewModel.networkLinkSpeedText)
                        }
                    }
                }
            }
        }
    }

    // MARK: - 7. Dynamic NPU / AI Card
    private var npuCard: some View {
        BentoCard(tileId: .npu, disposition: viewModel.layoutDisposition, tooltip: viewModel.npuTileTooltip) { tier in
            VStack(alignment: .leading, spacing: 4) {
                HStack(spacing: 6) {
                    Text(tier == .micro ? "NPU" : "NPU / AI")
                        .font(ObsidianTheme.uiFont(size: 11, weight: .semibold))
                        .foregroundColor(ObsidianTheme.mutedText)
                    Spacer(minLength: 0)
                    if tier == .full {
                        Text(viewModel.npuName)
                            .font(ObsidianTheme.uiFont(size: 11))
                            .foregroundColor(ObsidianTheme.secondaryText)
                            .lineLimit(1)
                            .truncationMode(.tail)
                    }
                }

                Text(viewModel.npuUtilText)
                    .font(ObsidianTheme.monoFont(size: 24, weight: .semibold))
                    .monospacedDigit()
                    .foregroundColor(ObsidianTheme.color(for: viewModel.npuSeverity))
                    .lineLimit(1)
                    .minimumScaleFactor(0.55)

                sparklineFrame {
                    SparklineView(
                        values: viewModel.npuHistory,
                        strokeColor: ObsidianTheme.color(for: viewModel.npuSeverity),
                        fillColor: ObsidianTheme.fillColor(for: viewModel.npuSeverity),
                        strokeWidth: 1.5,
                        minimum: 0,
                        maximum: 100,
                        showAreaFill: viewModel.showSparklineFill
                    )
                }
                .frame(minHeight: 16, maxHeight: .infinity)

                if tier == .full {
                    Text("Neural Compute Engine")
                        .font(ObsidianTheme.uiFont(size: 10.5, weight: .semibold))
                        .foregroundColor(ObsidianTheme.mutedText)
                        .lineLimit(1)
                }
            }
        }
    }

    // MARK: - Helpers
    private func sparklineFrame<Content: View>(@ViewBuilder content: () -> Content) -> some View {
        content()
            .padding(3)
            .background(ObsidianTheme.canvas)
            .clipShape(RoundedRectangle(cornerRadius: 4, style: .continuous))
            .overlay(
                RoundedRectangle(cornerRadius: 4, style: .continuous)
                    .stroke(ObsidianTheme.hairlineBorder, lineWidth: 1)
            )
    }

    private func keyValueRow(_ label: String, _ value: String) -> some View {
        HStack(spacing: 6) {
            Text(label)
                .font(ObsidianTheme.uiFont(size: 11, weight: .semibold))
                .foregroundColor(ObsidianTheme.mutedText)
                .lineLimit(1)
            Spacer(minLength: 0)
            Text(value)
                .font(ObsidianTheme.monoFont(size: 11.5))
                .foregroundColor(ObsidianTheme.secondaryText)
                .lineLimit(1)
                .truncationMode(.tail)
        }
    }

    private func wattColumn(label: String, value: String) -> some View {
        VStack(alignment: .leading, spacing: 1) {
            Text(label)
                .font(ObsidianTheme.uiFont(size: 9.5, weight: .semibold))
                .foregroundColor(ObsidianTheme.mutedText)
            Text(value)
                .font(ObsidianTheme.monoFont(size: 12, weight: .semibold))
                .foregroundColor(ObsidianTheme.primaryText)
                .lineLimit(1)
                .minimumScaleFactor(0.7)
        }
        .frame(maxWidth: .infinity, alignment: .leading)
    }

    private func thermalBar(ratio: Double, severity: MetricSeverity, height: CGFloat) -> some View {
        GeometryReader { geo in
            ZStack(alignment: .leading) {
                RoundedRectangle(cornerRadius: height / 2, style: .continuous)
                    .fill(ObsidianTheme.canvas)
                    .overlay(
                        RoundedRectangle(cornerRadius: height / 2, style: .continuous)
                            .stroke(ObsidianTheme.hairlineBorder, lineWidth: 0.5)
                    )
                RoundedRectangle(cornerRadius: height / 2, style: .continuous)
                    .fill(ObsidianTheme.color(for: severity))
                    .frame(width: max(0, geo.size.width * CGFloat(min(max(ratio, 0), 1))))
            }
        }
        .frame(height: height)
    }
}
