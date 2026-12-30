import SwiftUI
import TesselCore

/// Geometric vector Tessel emblem matching `src/Tessel.App/Controls/TesselLogoMark.xaml` 32x32 layout.
public struct TesselLogoMark: View {
    public init() {}

    public var body: some View {
        Canvas { ctx, size in
            let sx = size.width / 32.0
            let sy = size.height / 32.0

            func scaledRect(_ x: Double, _ y: Double, _ w: Double, _ h: Double) -> CGRect {
                CGRect(x: x * sx, y: y * sy, width: w * sx, height: h * sy)
            }

            // Outer Die Substrate Frame
            let outer = Path(roundedRect: scaledRect(1, 1, 30, 30), cornerRadius: 6 * min(sx, sy))
            ctx.fill(outer, with: .color(ObsidianTheme.canvas))
            ctx.stroke(outer, with: .color(ObsidianTheme.hairlineBorder), lineWidth: 1.5 * min(sx, sy))

            // Left Tall Die Tile (CPU Hero Anchor)
            let leftTile = Path(roundedRect: scaledRect(5, 5, 10, 22), cornerRadius: 2.2 * min(sx, sy))
            ctx.fill(leftTile, with: .color(ObsidianTheme.cardSurface))
            ctx.stroke(leftTile, with: .color(ObsidianTheme.severityNominal), lineWidth: 1.4 * min(sx, sy))

            // Inner Silicon-Die Accent
            let inner = Path(roundedRect: scaledRect(7.5, 8, 5, 16), cornerRadius: 1.0 * min(sx, sy))
            ctx.fill(inner, with: .color(ObsidianTheme.logoInnerAccent))

            // Top-Right Primary Accent Tile
            let topRight = Path(roundedRect: scaledRect(17, 5, 10, 10), cornerRadius: 2.2 * min(sx, sy))
            ctx.fill(topRight, with: .color(ObsidianTheme.severityNominal))

            // Bottom-Right Secondary Accent Tile
            let bottomRight = Path(roundedRect: scaledRect(17, 17, 10, 10), cornerRadius: 2.2 * min(sx, sy))
            ctx.fill(bottomRight, with: .color(ObsidianTheme.secondaryAccent))
        }
        .allowsHitTesting(false)
    }
}

/// Lightweight GPU-accelerated hardware telemetry sparkline preserving horizontal time alignment across nil gaps.
public struct SparklineView: View {
    public let values: [Double?]
    public let strokeColor: Color
    public let fillColor: Color
    public let strokeWidth: CGFloat
    public let minimum: Double
    public let maximum: Double
    public let autoScale: Bool
    public let autoScaleFloor: Double
    public let showAreaFill: Bool

    public init(
        values: [Double?],
        strokeColor: Color,
        fillColor: Color,
        strokeWidth: CGFloat = 1.5,
        minimum: Double = 0.0,
        maximum: Double = 100.0,
        autoScale: Bool = false,
        autoScaleFloor: Double = 1.0,
        showAreaFill: Bool = ObsidianTheme.showSparklineFill
    ) {
        self.values = values
        self.strokeColor = strokeColor
        self.fillColor = fillColor
        self.strokeWidth = strokeWidth
        self.minimum = minimum
        self.maximum = maximum
        self.autoScale = autoScale
        self.autoScaleFloor = autoScaleFloor
        self.showAreaFill = showAreaFill
    }

    public var body: some View {
        Canvas { ctx, size in
            guard size.width > 2, size.height > 2, !values.isEmpty else { return }

            let effectiveMin = autoScale ? 0.0 : minimum
            var effectiveMax = autoScale ? autoScaleFloor : maximum
            if autoScale {
                for v in values {
                    if let val = v, val.isFinite, val > effectiveMax {
                        effectiveMax = val
                    }
                }
            }
            let span = max(1e-9, effectiveMax - effectiveMin)
            let count = values.count
            let stepX = count > 1 ? Double(size.width) / Double(count - 1) : 0.0
            let padTop = Double(strokeWidth)
            let usableHeight = max(1.0, Double(size.height) - padTop * 2.0)

            var segments: [[CGPoint]] = []
            var currentSegment: [CGPoint] = []

            for (i, sample) in values.enumerated() {
                if let val = sample, val.isFinite {
                    let norm = min(max((val - effectiveMin) / span, 0.0), 1.0)
                    let x = count == 1 ? Double(size.width) : Double(i) * stepX
                    let y = padTop + (1.0 - norm) * usableHeight
                    currentSegment.append(CGPoint(x: x, y: y))
                } else if !currentSegment.isEmpty {
                    segments.append(currentSegment)
                    currentSegment.removeAll(keepingCapacity: true)
                }
            }
            if !currentSegment.isEmpty {
                segments.append(currentSegment)
            }

            let bottomY = size.height
            for segment in segments where !segment.isEmpty {
                if segment.count == 1 {
                    let pt = segment[0]
                    let dot = Path(ellipseIn: CGRect(x: pt.x - 1.5, y: pt.y - 1.5, width: 3, height: 3))
                    ctx.fill(dot, with: .color(strokeColor))
                    continue
                }

                var strokePath = Path()
                strokePath.move(to: segment[0])
                for pt in segment.dropFirst() {
                    strokePath.addLine(to: pt)
                }

                var areaPath = strokePath
                areaPath.addLine(to: CGPoint(x: segment.last!.x, y: bottomY))
                areaPath.addLine(to: CGPoint(x: segment.first!.x, y: bottomY))
                areaPath.closeSubpath()

                if showAreaFill {
                    ctx.fill(areaPath, with: .color(fillColor))
                }
                ctx.stroke(
                    strokePath,
                    with: .color(strokeColor),
                    style: StrokeStyle(lineWidth: strokeWidth, lineCap: .round, lineJoin: .round)
                )
            }
        }
        .allowsHitTesting(false)
    }
}

/// Compact vertical bar-spectrum control representing per-core/thread utilization inside `< 380pt` MiniStrip HUD.
public struct CoreSpectrumView: View {
    public let cores: [CoreTileItem]

    public init(cores: [CoreTileItem]) {
        self.cores = cores
    }

    public var body: some View {
        Canvas { ctx, size in
            guard size.width > 2, size.height > 2, !cores.isEmpty else { return }

            let gap: Double = cores.count > 16 ? 1.0 : 2.0
            let totalGap = gap * Double(max(0, cores.count - 1))
            let barWidth = max(1.5, (Double(size.width) - totalGap) / Double(cores.count))
            let h = Double(size.height)

            for (i, core) in cores.enumerated() {
                let x = Double(i) * (barWidth + gap)
                if x >= Double(size.width) { break }
                let clampedW = min(barWidth, Double(size.width) - x)

                let trackRect = CGRect(x: x, y: 0, width: clampedW, height: h)
                ctx.fill(Path(trackRect), with: .color(ObsidianTheme.secondarySurface))

                let ratio = min(max(core.loadPercent / 100.0, 0.0), 1.0)
                let fillHeight = max(ratio > 0.01 ? 1.5 : 0.0, ratio * h)
                if fillHeight > 0.0 {
                    let visual = core.heatmapVisual
                    let topY = h - fillHeight
                    ctx.fill(Path(CGRect(x: x, y: topY, width: clampedW, height: fillHeight)), with: .color(ObsidianTheme.color(from: visual.fillColor)))
                    let capHeight = min(1.5, fillHeight)
                    ctx.fill(Path(CGRect(x: x, y: topY, width: clampedW, height: capHeight)), with: .color(ObsidianTheme.color(from: visual.borderColor)))
                }
            }
        }
        .allowsHitTesting(false)
    }
}

/// Tightly packed Luminous Intensity Heatmap ("Silicon Die" grid) for CPU cores and logical threads.
public struct CoreMatrixView: View {
    public let cores: [CoreTileItem]
    public let coreDisplayMode: CoreDisplayMode
    public let hasDistinctLogicalThreads: Bool
    public let tier: TileDensityTier
    public let onSelectMode: (CoreDisplayMode) -> Void

    public init(
        cores: [CoreTileItem],
        coreDisplayMode: CoreDisplayMode,
        hasDistinctLogicalThreads: Bool,
        tier: TileDensityTier,
        onSelectMode: @escaping (CoreDisplayMode) -> Void
    ) {
        self.cores = cores
        self.coreDisplayMode = coreDisplayMode
        self.hasDistinctLogicalThreads = hasDistinctLogicalThreads
        self.tier = tier
        self.onSelectMode = onSelectMode
    }

    public var body: some View {
        VStack(spacing: 4) {
            // Compact Header with optional Physical | Logical Toggle
            HStack(spacing: 6) {
                if tier != .micro {
                    Text("SILICON DIE")
                        .font(ObsidianTheme.uiFont(size: 10.5, weight: .semibold))
                        .foregroundColor(ObsidianTheme.mutedText)
                        .lineLimit(1)
                }
                Spacer(minLength: 0)

                if hasDistinctLogicalThreads {
                    HStack(spacing: 2) {
                        modePillButton(title: "Physical", mode: .physical)
                        modePillButton(title: "Logical", mode: .logical)
                    }
                    .padding(2)
                    .background(ObsidianTheme.canvas)
                    .clipShape(RoundedRectangle(cornerRadius: 4, style: .continuous))
                    .overlay(
                        RoundedRectangle(cornerRadius: 4, style: .continuous)
                            .stroke(ObsidianTheme.hairlineBorder, lineWidth: 1)
                    )
                }
            }

            // Tightly Packed Heatmap Grid filling 100% of remaining card height
            GeometryReader { geo in
                let dims = SiliconDieHeatmapMapper.computeGrid(
                    tileCount: cores.count,
                    availableWidth: Double(geo.size.width),
                    availableHeight: Double(geo.size.height)
                )
                let cols = max(1, dims.columns)
                let rows = max(1, dims.rows)
                let cellW = max(1.0, geo.size.width / CGFloat(cols))
                let cellH = max(1.0, geo.size.height / CGFloat(rows))

                VStack(spacing: 0) {
                    ForEach(0..<rows, id: \.self) { row in
                        HStack(spacing: 0) {
                            ForEach(0..<cols, id: \.self) { col in
                                let idx = row * cols + col
                                if idx < cores.count {
                                    heatmapCell(cores[idx])
                                        .frame(width: cellW, height: cellH)
                                } else {
                                    Color.clear
                                        .frame(width: cellW, height: cellH)
                                }
                            }
                        }
                    }
                }
            }
            .frame(maxWidth: .infinity, maxHeight: .infinity)
            .clipped()
        }
    }

    @ViewBuilder
    private func modePillButton(title: String, mode: CoreDisplayMode) -> some View {
        let active = coreDisplayMode == mode
        Button(action: { onSelectMode(mode) }) {
            Text(title)
                .font(ObsidianTheme.uiFont(size: 10, weight: .medium))
                .foregroundColor(active ? ObsidianTheme.severityNominal : ObsidianTheme.mutedText)
                .padding(.horizontal, 6)
                .padding(.vertical, 2)
                .background(active ? ObsidianTheme.secondarySurface : Color.clear)
                .clipShape(RoundedRectangle(cornerRadius: 3, style: .continuous))
        }
        .buttonStyle(.plain)
    }

    @ViewBuilder
    private func heatmapCell(_ tile: CoreTileItem) -> some View {
        let visual = tile.heatmapVisual
        let fill = ObsidianTheme.color(from: visual.fillColor)
        let border = ObsidianTheme.color(from: visual.borderColor)
        let text = ObsidianTheme.color(from: visual.textColor)

        ZStack {
            RoundedRectangle(cornerRadius: 3, style: .continuous)
                .fill(fill)
            RoundedRectangle(cornerRadius: 3, style: .continuous)
                .stroke(border, lineWidth: 1)
            if visual.glowOpacity > 0.01 {
                RoundedRectangle(cornerRadius: 2, style: .continuous)
                    .stroke(border, lineWidth: 1.5)
                    .opacity(visual.glowOpacity)
                    .padding(1)
            }
            VStack(spacing: 0) {
                Text(tile.label)
                    .font(ObsidianTheme.monoFont(size: 9.5, weight: .regular))
                    .foregroundColor(text.opacity(0.88))
                    .lineLimit(1)
                    .minimumScaleFactor(0.55)
                Text(tile.loadText)
                    .font(ObsidianTheme.monoFont(size: 12, weight: .semibold))
                    .monospacedDigit()
                    .foregroundColor(text)
                    .lineLimit(1)
                    .minimumScaleFactor(0.55)
            }
            .padding(.horizontal, 3)
            .padding(.vertical, 2)
        }
        .padding(1.5)
        .clipped()
        .help(tile.tooltipText)
    }
}
