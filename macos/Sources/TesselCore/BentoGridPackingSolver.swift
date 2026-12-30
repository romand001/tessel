import Foundation

/// High-level layout strategy selected by the aspect-ratio-aware grid packing solver.
public enum PackingDisposition: String, Codable, Equatable, Sendable {
    case leftAnchored = "LeftAnchored"
    case topAnchored = "TopAnchored"
    case horizontalRibbon = "HorizontalRibbon"
    case miniStrip = "MiniStrip"
}

/// Exact rectangle and adaptive density tier assigned to a single dashboard tile.
public struct TilePlacement: Equatable, Sendable {
    public let tileId: DashboardTileId
    public let x: Double
    public let y: Double
    public let width: Double
    public let height: Double
    public let densityTier: TileDensityTier

    public init(
        tileId: DashboardTileId,
        x: Double,
        y: Double,
        width: Double,
        height: Double,
        densityTier: TileDensityTier
    ) {
        self.tileId = tileId
        self.x = x
        self.y = y
        self.width = width
        self.height = height
        self.densityTier = densityTier
    }
}

/// Complete zero-scroll, gap-free viewport packing plan for all active dashboard tiles.
public struct BentoPackingPlan: Equatable, Sendable {
    public let disposition: PackingDisposition
    public let viewportWidth: Double
    public let viewportHeight: Double
    public let placements: [TilePlacement]

    public init(
        disposition: PackingDisposition,
        viewportWidth: Double,
        viewportHeight: Double,
        placements: [TilePlacement]
    ) {
        self.disposition = disposition
        self.viewportWidth = viewportWidth
        self.viewportHeight = viewportHeight
        self.placements = placements
    }
}

/// Pure, deterministic, aspect-ratio-aware grid packing solver filling 100% of the viewport with zero orphan holes.
public enum BentoGridPackingSolver {
    /// Computes an exact non-overlapping, gap-free tile partition for the given viewport dimensions,
    /// NPU visibility, and whether narrow widths may enter MiniStrip.
    public static func solve(
        viewportWidth: Double,
        viewportHeight: Double,
        includeNpu: Bool,
        allowMiniStrip: Bool = true
    ) -> BentoPackingPlan {
        let w = viewportWidth.isFinite ? max(1.0, viewportWidth) : 1.0
        let h = viewportHeight.isFinite ? max(1.0, viewportHeight) : 1.0

        var placements: [TilePlacement] = []
        placements.reserveCapacity(includeNpu ? 7 : 6)
        let disposition: PackingDisposition

        // Select layout disposition from width, height, and aspect ratio
        if allowMiniStrip && w < LayoutModeResolver.miniStripMaxWidth {
            disposition = .miniStrip
            packMiniStrip(&placements, w: w, h: h, includeNpu: includeNpu)
        } else if h < 340.0 {
            disposition = .horizontalRibbon
            packHorizontalRibbon(&placements, w: w, h: h, includeNpu: includeNpu)
        } else if (w >= 1080.0 && (w / h) >= 1.25) || (w >= 760.0 && (w / h) >= 1.45) {
            disposition = .leftAnchored
            packLeftAnchored(&placements, w: w, h: h, includeNpu: includeNpu)
        } else {
            disposition = .topAnchored
            packTopAnchored(&placements, w: w, h: h, includeNpu: includeNpu)
        }

        return BentoPackingPlan(
            disposition: disposition,
            viewportWidth: w,
            viewportHeight: h,
            placements: placements
        )
    }

    /// Computes an exact non-overlapping, gap-free tile partition for an arbitrary non-empty subset of visible tiles.
    public static func solveVisible(
        viewportWidth: Double,
        viewportHeight: Double,
        visibleTiles: [DashboardTileId],
        allowMiniStrip: Bool = true
    ) -> BentoPackingPlan {
        var visibleSet = Set(visibleTiles)
        if visibleSet.isEmpty {
            visibleSet.insert(.cpu)
        }

        let allCorePresent =
            visibleSet.contains(.cpu) &&
            visibleSet.contains(.gpu) &&
            visibleSet.contains(.memory) &&
            visibleSet.contains(.thermalsPower) &&
            visibleSet.contains(.storage) &&
            visibleSet.contains(.network)

        if allCorePresent {
            return solve(
                viewportWidth: viewportWidth,
                viewportHeight: viewportHeight,
                includeNpu: visibleSet.contains(.npu),
                allowMiniStrip: allowMiniStrip
            )
        }

        let w = viewportWidth.isFinite ? max(1.0, viewportWidth) : 1.0
        let h = viewportHeight.isFinite ? max(1.0, viewportHeight) : 1.0
        let canonicalOrder: [DashboardTileId] = [.cpu, .gpu, .memory, .thermalsPower, .storage, .network, .npu]
        let ordered = canonicalOrder.filter { visibleSet.contains($0) }

        let disposition: PackingDisposition
        if allowMiniStrip && w < LayoutModeResolver.miniStripMaxWidth {
            disposition = .miniStrip
        } else if h < 340.0 {
            disposition = .horizontalRibbon
        } else if (w >= 1080.0 && (w / h) >= 1.25) || (w >= 760.0 && (w / h) >= 1.45) {
            disposition = .leftAnchored
        } else {
            disposition = .topAnchored
        }

        var placements: [TilePlacement] = []
        placements.reserveCapacity(ordered.count)

        if ordered.count == 1 {
            placements.append(createPlacement(ordered[0], x: 0.0, y: 0.0, width: w, height: h))
            return BentoPackingPlan(disposition: disposition, viewportWidth: w, viewportHeight: h, placements: placements)
        }

        if disposition == .miniStrip {
            let items = ordered.map { t in (t, t == .cpu ? 1.45 : (t == .npu ? 0.95 : 1.0)) }
            partitionColumn(&placements, x: 0.0, startY: 0.0, width: w, totalHeight: h, items: items)
            return BentoPackingPlan(disposition: disposition, viewportWidth: w, viewportHeight: h, placements: placements)
        }

        if disposition == .horizontalRibbon {
            let items = ordered.map { t in (t, t == .cpu ? 1.9 : (t == .thermalsPower ? 1.15 : 1.0)) }
            partitionRow(&placements, startX: 0.0, y: 0.0, totalWidth: w, height: h, items: items)
            return BentoPackingPlan(disposition: disposition, viewportWidth: w, viewportHeight: h, placements: placements)
        }

        let hasCpu = ordered[0] == .cpu
        if disposition == .leftAnchored {
            if hasCpu {
                let rest = Array(ordered.dropFirst())
                let cpuWidth = w * (rest.count <= 2 ? 0.50 : 0.41)
                placements.append(createPlacement(.cpu, x: 0.0, y: 0.0, width: cpuWidth, height: h))
                packBalancedGrid(&placements, x: cpuWidth, y: 0.0, width: w - cpuWidth, height: h, tiles: rest, preferVerticalForTwo: true)
            } else {
                packBalancedGrid(&placements, x: 0.0, y: 0.0, width: w, height: h, tiles: ordered, preferVerticalForTwo: false)
            }
            return BentoPackingPlan(disposition: disposition, viewportWidth: w, viewportHeight: h, placements: placements)
        }

        // TopAnchored
        if hasCpu {
            let rest = Array(ordered.dropFirst())
            let cpuHeight = h * (w < 600.0 ? 0.36 : 0.42)
            placements.append(createPlacement(.cpu, x: 0.0, y: 0.0, width: w, height: cpuHeight))
            packBalancedGrid(&placements, x: 0.0, y: cpuHeight, width: w, height: h - cpuHeight, tiles: rest, preferVerticalForTwo: w < 520.0)
        } else {
            packBalancedGrid(&placements, x: 0.0, y: 0.0, width: w, height: h, tiles: ordered, preferVerticalForTwo: w < 520.0)
        }
        return BentoPackingPlan(disposition: disposition, viewportWidth: w, viewportHeight: h, placements: placements)
    }

    private static func packBalancedGrid(
        _ placements: inout [TilePlacement],
        x: Double,
        y: Double,
        width: Double,
        height: Double,
        tiles: [DashboardTileId],
        preferVerticalForTwo: Bool
    ) {
        if tiles.isEmpty { return }
        if tiles.count == 1 {
            placements.append(createPlacement(tiles[0], x: x, y: y, width: width, height: height))
            return
        }
        if tiles.count == 2 {
            let items: [(DashboardTileId, Double)] = [(tiles[0], 1.0), (tiles[1], 1.0)]
            if preferVerticalForTwo {
                partitionColumn(&placements, x: x, startY: y, width: width, totalHeight: height, items: items)
            } else {
                partitionRow(&placements, startX: x, y: y, totalWidth: width, height: height, items: items)
            }
            return
        }
        if tiles.count == 3 && width >= 600.0 {
            partitionRow(&placements, startX: x, y: y, totalWidth: width, height: height, items: tiles.map { ($0, 1.0) })
            return
        }

        let row1Count = (tiles.count + 1) / 2
        let row1Height = height * 0.50
        let row2Height = height - row1Height
        partitionRow(&placements, startX: x, y: y, totalWidth: width, height: row1Height, items: tiles.prefix(row1Count).map { ($0, 1.0) })
        partitionRow(&placements, startX: x, y: y + row1Height, totalWidth: width, height: row2Height, items: tiles.dropFirst(row1Count).map { ($0, 1.0) })
    }

    private static func packMiniStrip(_ placements: inout [TilePlacement], w: Double, h: Double, includeNpu: Bool) {
        if includeNpu {
            partitionColumn(&placements, x: 0.0, startY: 0.0, width: w, totalHeight: h, items: [
                (.cpu, 1.45),
                (.gpu, 1.0),
                (.memory, 1.0),
                (.thermalsPower, 1.0),
                (.storage, 1.0),
                (.network, 1.0),
                (.npu, 0.95)
            ])
        } else {
            partitionColumn(&placements, x: 0.0, startY: 0.0, width: w, totalHeight: h, items: [
                (.cpu, 1.45),
                (.gpu, 1.0),
                (.memory, 1.0),
                (.thermalsPower, 1.0),
                (.storage, 1.0),
                (.network, 1.0)
            ])
        }
    }

    private static func packHorizontalRibbon(_ placements: inout [TilePlacement], w: Double, h: Double, includeNpu: Bool) {
        if includeNpu {
            partitionRow(&placements, startX: 0.0, y: 0.0, totalWidth: w, height: h, items: [
                (.cpu, 0.25),
                (.gpu, 0.13),
                (.memory, 0.13),
                (.thermalsPower, 0.15),
                (.storage, 0.115),
                (.network, 0.115),
                (.npu, 0.11)
            ])
        } else {
            partitionRow(&placements, startX: 0.0, y: 0.0, totalWidth: w, height: h, items: [
                (.cpu, 0.28),
                (.gpu, 0.15),
                (.memory, 0.15),
                (.thermalsPower, 0.16),
                (.storage, 0.13),
                (.network, 0.13)
            ])
        }
    }

    private static func packLeftAnchored(_ placements: inout [TilePlacement], w: Double, h: Double, includeNpu: Bool) {
        let cpuWidth = w * (includeNpu ? 0.39 : 0.41)
        let rightWidth = w - cpuWidth
        placements.append(createPlacement(.cpu, x: 0.0, y: 0.0, width: cpuWidth, height: h))

        let row1Height = h * 0.50
        let row2Height = h - row1Height

        if includeNpu {
            partitionRow(&placements, startX: cpuWidth, y: 0.0, totalWidth: rightWidth, height: row1Height, items: [
                (.gpu, 0.39),
                (.memory, 0.39),
                (.npu, 0.22)
            ])
        } else {
            partitionRow(&placements, startX: cpuWidth, y: 0.0, totalWidth: rightWidth, height: row1Height, items: [
                (.gpu, 0.50),
                (.memory, 0.50)
            ])
        }

        partitionRow(&placements, startX: cpuWidth, y: row1Height, totalWidth: rightWidth, height: row2Height, items: [
            (.thermalsPower, 0.36),
            (.storage, 0.32),
            (.network, 0.32)
        ])
    }

    private static func packTopAnchored(_ placements: inout [TilePlacement], w: Double, h: Double, includeNpu: Bool) {
        let cpuHeight = h * (w < 600.0 ? 0.34 : 0.40)
        let remY = cpuHeight
        let remHeight = h - cpuHeight
        placements.append(createPlacement(.cpu, x: 0.0, y: 0.0, width: w, height: cpuHeight))

        if w >= 600.0 {
            let row1Height = remHeight * 0.50
            let row2Height = remHeight - row1Height

            if includeNpu {
                partitionRow(&placements, startX: 0.0, y: remY, totalWidth: w, height: row1Height, items: [
                    (.gpu, 0.39),
                    (.memory, 0.39),
                    (.npu, 0.22)
                ])
            } else {
                partitionRow(&placements, startX: 0.0, y: remY, totalWidth: w, height: row1Height, items: [
                    (.gpu, 0.50),
                    (.memory, 0.50)
                ])
            }

            partitionRow(&placements, startX: 0.0, y: remY + row1Height, totalWidth: w, height: row2Height, items: [
                (.thermalsPower, 0.36),
                (.storage, 0.32),
                (.network, 0.32)
            ])
            return
        }

        // Narrower 380..599.9 viewports avoid 3-column squeeze by stacking 2 balanced columns
        if includeNpu {
            let row1Height = remHeight * 0.34
            let row2Height = remHeight * 0.34
            let row3Height = remHeight - row1Height - row2Height

            partitionRow(&placements, startX: 0.0, y: remY, totalWidth: w, height: row1Height, items: [
                (.gpu, 0.50),
                (.memory, 0.50)
            ])

            partitionRow(&placements, startX: 0.0, y: remY + row1Height, totalWidth: w, height: row2Height, items: [
                (.thermalsPower, 0.54),
                (.storage, 0.46)
            ])

            partitionRow(&placements, startX: 0.0, y: remY + row1Height + row2Height, totalWidth: w, height: row3Height, items: [
                (.network, 0.56),
                (.npu, 0.44)
            ])
        } else {
            let leftWidth = w * 0.50
            let rightWidth = w - leftWidth

            partitionColumn(&placements, x: 0.0, startY: remY, width: leftWidth, totalHeight: remHeight, items: [
                (.gpu, 0.50),
                (.thermalsPower, 0.50)
            ])

            partitionColumn(&placements, x: leftWidth, startY: remY, width: rightWidth, totalHeight: remHeight, items: [
                (.memory, 0.36),
                (.storage, 0.32),
                (.network, 0.32)
            ])
        }
    }

    private static func partitionRow(
        _ placements: inout [TilePlacement],
        startX: Double,
        y: Double,
        totalWidth: Double,
        height: Double,
        items: [(DashboardTileId, Double)]
    ) {
        let totalWeight = items.reduce(0.0) { $0 + $1.1 }
        var cursorX = startX
        let endX = startX + totalWidth

        for i in 0..<items.count {
            let tileWidth = i == items.count - 1
                ? endX - cursorX
                : totalWidth * (items[i].1 / totalWeight)
            placements.append(createPlacement(items[i].0, x: cursorX, y: y, width: tileWidth, height: height))
            cursorX += tileWidth
        }
    }

    private static func partitionColumn(
        _ placements: inout [TilePlacement],
        x: Double,
        startY: Double,
        width: Double,
        totalHeight: Double,
        items: [(DashboardTileId, Double)]
    ) {
        let totalWeight = items.reduce(0.0) { $0 + $1.1 }
        var cursorY = startY
        let endY = startY + totalHeight

        for i in 0..<items.count {
            let tileHeight = i == items.count - 1
                ? endY - cursorY
                : totalHeight * (items[i].1 / totalWeight)
            placements.append(createPlacement(items[i].0, x: x, y: cursorY, width: width, height: tileHeight))
            cursorY += tileHeight
        }
    }

    private static func createPlacement(
        _ tileId: DashboardTileId,
        x: Double,
        y: Double,
        width: Double,
        height: Double
    ) -> TilePlacement {
        let tier = TileDensityResolver.resolve(tileId: tileId, width: width, height: height)
        return TilePlacement(tileId: tileId, x: x, y: y, width: width, height: height, densityTier: tier)
    }
}
