import Foundation

/// Immutable 8-bit sRGB color triple for pure domain heatmap calculations.
public struct RgbColor: Equatable, Hashable, Sendable {
    public let r: UInt8
    public let g: UInt8
    public let b: UInt8

    public init(r: UInt8, g: UInt8, b: UInt8) {
        self.r = r
        self.g = g
        self.b = b
    }
}

/// Resolved visual attributes for a single Silicon Die CPU core heatmap cell.
public struct HeatmapCellVisual: Equatable, Sendable {
    public let normalizedLoad: Double
    public let relativeLuminance: Double
    public let fillColor: RgbColor
    public let borderColor: RgbColor
    public let textColor: RgbColor
    public let glowOpacity: Double

    public init(
        normalizedLoad: Double,
        relativeLuminance: Double,
        fillColor: RgbColor,
        borderColor: RgbColor,
        textColor: RgbColor,
        glowOpacity: Double
    ) {
        self.normalizedLoad = normalizedLoad
        self.relativeLuminance = relativeLuminance
        self.fillColor = fillColor
        self.borderColor = borderColor
        self.textColor = textColor
        self.glowOpacity = glowOpacity
    }
}

/// Balanced grid dimensions for the Silicon Die core matrix.
public struct SiliconDieGridDimensions: Equatable, Sendable {
    public let columns: Int
    public let rows: Int

    public init(columns: Int, rows: Int) {
        self.columns = columns
        self.rows = rows
    }
}

/// Maps CPU core utilization onto a continuous linear-RGB luminance curve and resolves Silicon Die grid dimensions.
public enum SiliconDieHeatmapMapper {
    public static let idleFillColor = RgbColor(r: 21, g: 25, b: 34)       // #151922
    public static let idleBorderColor = RgbColor(r: 38, g: 43, b: 54)     // #262B36
    public static let mutedTextColor = RgbColor(r: 139, g: 147, b: 164)   // #8B93A4
    public static let lightTextColor = RgbColor(r: 255, g: 255, b: 255)   // #FFFFFF
    public static let darkTextColor = RgbColor(r: 3, g: 4, b: 7)          // #030407

    private static let darkTextLuminance: Double = computeSrgbLuminance(darkTextColor)
    private static let lightTextLuminance: Double = 1.0
    private static let idleRelativeLuminance: Double = computeSrgbLuminance(idleFillColor)

    private static let stops: [(stop: Double, fill: RgbColor, border: RgbColor)] = [
        (0.00, RgbColor(r: 21, g: 25, b: 34), RgbColor(r: 38, g: 43, b: 54)),     // #151922 | #262B36
        (0.40, RgbColor(r: 22, g: 115, b: 152), RgbColor(r: 56, g: 189, b: 248)), // #167398 | #38BDF8
        (0.72, RgbColor(r: 204, g: 122, b: 12), RgbColor(r: 245, g: 158, b: 11)), // #CC7A0C | #F59E0B
        (1.00, RgbColor(r: 251, g: 113, b: 133), RgbColor(r: 255, g: 143, b: 163)) // #FB7185 | #FF8FA3
    ]

    /// Maps a core utilization percentage (0..100) onto the Silicon Die luminous intensity curve.
    /// Nil, NaN, or infinite values return the idle muted state.
    public static func map(_ loadPercent: Double?) -> HeatmapCellVisual {
        guard let raw = loadPercent, raw.isFinite else {
            return HeatmapCellVisual(
                normalizedLoad: 0.0,
                relativeLuminance: idleRelativeLuminance,
                fillColor: idleFillColor,
                borderColor: idleBorderColor,
                textColor: mutedTextColor,
                glowOpacity: 0.0
            )
        }

        let clampedLoad = min(max(raw, 0.0), 100.0)
        let t = clampedLoad / 100.0

        var segmentIndex = 0
        for i in 0..<(stops.count - 1) {
            if t >= stops[i].stop {
                segmentIndex = i
            }
        }

        let start = stops[segmentIndex]
        let end = stops[segmentIndex + 1]
        let span = end.stop - start.stop
        let localT = span > 0.0 ? min(max((t - start.stop) / span, 0.0), 1.0) : 0.0

        let (fillLr, fillLg, fillLb) = interpolateLinearRgb(start.fill, end.fill, t: localT)
        let fillColor = linearRgbToSrgb(r: fillLr, g: fillLg, b: fillLb)
        let continuousLuminance = (0.2126 * fillLr) + (0.7152 * fillLg) + (0.0722 * fillLb)

        let (borderLr, borderLg, borderLb) = interpolateLinearRgb(start.border, end.border, t: localT)
        let borderColor = linearRgbToSrgb(r: borderLr, g: borderLg, b: borderLb)

        let textColor = selectHighContrastText(background: fillColor)

        let glowOpacity: Double = t <= 0.70
            ? 0.0
            : min(max(((t - 0.70) / 0.30) * 0.65, 0.0), 0.65)

        return HeatmapCellVisual(
            normalizedLoad: t,
            relativeLuminance: continuousLuminance,
            fillColor: fillColor,
            borderColor: borderColor,
            textColor: textColor,
            glowOpacity: glowOpacity
        )
    }

    /// Computes balanced grid column and row counts minimizing cell aspect-ratio distortion and empty orphan cells.
    public static func computeGrid(
        tileCount: Int,
        availableWidth: Double,
        availableHeight: Double
    ) -> SiliconDieGridDimensions {
        if tileCount <= 0 {
            return SiliconDieGridDimensions(columns: 1, rows: 1)
        }

        let hasValidBounds = availableWidth > 0.0
            && availableHeight > 0.0
            && availableWidth.isFinite
            && availableHeight.isFinite

        let effectiveW = hasValidBounds ? availableWidth : (tileCount >= 16 ? 400.0 : 300.0)
        let effectiveH = hasValidBounds ? availableHeight : 200.0

        var bestCols = 1
        var bestRows = tileCount
        var bestScore = Double.infinity

        for cols in 1...tileCount {
            let rows = Int(ceil(Double(tileCount) / Double(cols)))
            let cellW = effectiveW / Double(cols)
            let cellH = effectiveH / Double(rows)
            let aspectDistortion = max(cellW / cellH, cellH / cellW)

            let totalCells = cols * rows
            let orphanRatio = Double(totalCells - tileCount) / Double(totalCells)
            let tallTieBreaker = cellW < cellH ? 1e-4 : 0.0
            let score = aspectDistortion + (0.35 * orphanRatio) + tallTieBreaker

            if score < bestScore {
                bestScore = score
                bestCols = cols
                bestRows = rows
            }
        }

        return SiliconDieGridDimensions(columns: bestCols, rows: bestRows)
    }

    private static func interpolateLinearRgb(_ a: RgbColor, _ b: RgbColor, t: Double) -> (Double, Double, Double) {
        let ar = srgbChannelToLinear(a.r)
        let ag = srgbChannelToLinear(a.g)
        let ab = srgbChannelToLinear(a.b)

        let br = srgbChannelToLinear(b.r)
        let bg = srgbChannelToLinear(b.g)
        let bb = srgbChannelToLinear(b.b)

        return (
            ar + ((br - ar) * t),
            ag + ((bg - ag) * t),
            ab + ((bb - ab) * t)
        )
    }

    private static func linearRgbToSrgb(r: Double, g: Double, b: Double) -> RgbColor {
        RgbColor(
            r: linearToSrgbChannel(r),
            g: linearToSrgbChannel(g),
            b: linearToSrgbChannel(b)
        )
    }

    private static func selectHighContrastText(background: RgbColor) -> RgbColor {
        let bgLuminance = computeSrgbLuminance(background)
        let contrastWithLight = (lightTextLuminance + 0.05) / (bgLuminance + 0.05)
        let contrastWithDark = (bgLuminance + 0.05) / (darkTextLuminance + 0.05)
        return contrastWithLight >= contrastWithDark ? lightTextColor : darkTextColor
    }

    public static func computeSrgbLuminance(_ color: RgbColor) -> Double {
        let r = srgbChannelToLinear(color.r)
        let g = srgbChannelToLinear(color.g)
        let b = srgbChannelToLinear(color.b)
        return (0.2126 * r) + (0.7152 * g) + (0.0722 * b)
    }

    private static func srgbChannelToLinear(_ channel: UInt8) -> Double {
        let c = Double(channel) / 255.0
        return c <= 0.04045
            ? c / 12.92
            : pow((c + 0.055) / 1.055, 2.4)
    }

    private static func linearToSrgbChannel(_ linear: Double) -> UInt8 {
        let clamped = min(max(linear, 0.0), 1.0)
        let srgb = clamped <= 0.0031308
            ? clamped * 12.92
            : (1.055 * pow(clamped, 1.0 / 2.4)) - 0.055
        // Match .NET Math.Round (banker's rounding / toNearestOrEven)
        let rounded = Int((srgb * 255.0).rounded(.toNearestOrEven))
        return UInt8(min(max(rounded, 0), 255))
    }
}
