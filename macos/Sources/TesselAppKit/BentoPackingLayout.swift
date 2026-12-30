import SwiftUI
import TesselCore

/// Layout value key tagging each subview inside `BentoPackingLayout` with its canonical `DashboardTileId`.
public struct BentoTileIdKey: LayoutValueKey {
    public static let defaultValue: DashboardTileId = .cpu
}

public extension View {
    func bentoTileId(_ id: DashboardTileId) -> some View {
        layoutValue(key: BentoTileIdKey.self, value: id)
    }
}

/// Synchronous SwiftUI `Layout` delegating viewport partitioning to `BentoGridPackingSolver`
/// for 1:1 cursor resize tracking with zero scrollbars, zero overlap, and zero orphan holes.
public struct BentoPackingLayout: Layout {
    public let includeNpu: Bool
    public let allowMiniStrip: Bool
    public let visibleTiles: [DashboardTileId]?

    public init(includeNpu: Bool, allowMiniStrip: Bool, visibleTiles: [DashboardTileId]? = nil) {
        self.includeNpu = includeNpu
        self.allowMiniStrip = allowMiniStrip
        self.visibleTiles = visibleTiles
    }

    public func sizeThatFits(proposal: ProposedViewSize, subviews: Subviews, cache: inout ()) -> CGSize {
        let width = max(1.0, proposal.width ?? 1240.0)
        let height = max(1.0, proposal.height ?? 720.0)
        return CGSize(width: width, height: height)
    }

    public func placeSubviews(in bounds: CGRect, proposal: ProposedViewSize, subviews: Subviews, cache: inout ()) {
        let width = max(1.0, Double(bounds.width))
        let height = max(1.0, Double(bounds.height))
        let plan: BentoPackingPlan
        if let tiles = visibleTiles, !tiles.isEmpty {
            plan = BentoGridPackingSolver.solveVisible(
                viewportWidth: width,
                viewportHeight: height,
                visibleTiles: tiles,
                allowMiniStrip: allowMiniStrip
            )
        } else {
            plan = BentoGridPackingSolver.solve(
                viewportWidth: width,
                viewportHeight: height,
                includeNpu: includeNpu,
                allowMiniStrip: allowMiniStrip
            )
        }

        var placementMap: [DashboardTileId: TilePlacement] = [:]
        for p in plan.placements {
            placementMap[p.tileId] = p
        }

        for subview in subviews {
            let tileId = subview[BentoTileIdKey.self]
            if let p = placementMap[tileId] {
                let origin = CGPoint(x: bounds.minX + p.x, y: bounds.minY + p.y)
                let size = ProposedViewSize(width: p.width, height: p.height)
                subview.place(at: origin, anchor: .topLeading, proposal: size)
            } else {
                // Collapse hidden dynamic tiles (such as NPU when unavailable) cleanly off-layout
                subview.place(at: bounds.origin, anchor: .topLeading, proposal: ProposedViewSize(width: 0, height: 0))
            }
        }
    }
}

/// Adaptive Obsidian bento card container resolving its own `TileDensityTier` from the allocated geometry.
public struct BentoCard<Content: View>: View {
    public let tileId: DashboardTileId
    public let disposition: PackingDisposition
    public let tooltip: String
    private let content: (TileDensityTier) -> Content

    public init(
        tileId: DashboardTileId,
        disposition: PackingDisposition,
        tooltip: String,
        @ViewBuilder content: @escaping (TileDensityTier) -> Content
    ) {
        self.tileId = tileId
        self.disposition = disposition
        self.tooltip = tooltip
        self.content = content
    }

    public var body: some View {
        GeometryReader { geo in
            let tier = TileDensityResolver.resolve(
                tileId: tileId,
                width: Double(geo.size.width),
                height: Double(geo.size.height)
            )
            let pad = ObsidianTheme.cardPaddingInsets(tier: tier, disposition: disposition)
            let margin = ObsidianTheme.cardMarginInsets(tier: tier, disposition: disposition)

            content(tier)
                .padding(pad)
                .frame(maxWidth: .infinity, maxHeight: .infinity, alignment: .topLeading)
                .background(ObsidianTheme.cardSurface)
                .clipShape(RoundedRectangle(cornerRadius: 6, style: .continuous))
                .overlay(
                    RoundedRectangle(cornerRadius: 6, style: .continuous)
                        .stroke(ObsidianTheme.hairlineBorder, lineWidth: 1)
                )
                .padding(margin)
                .help(tooltip)
        }
        .clipped()
    }
}

/// Compact MiniStrip single-row card container for `< 380pt` HUD mode.
public struct MiniStripCard<Content: View>: View {
    public let tooltip: String
    private let content: () -> Content

    public init(tooltip: String, @ViewBuilder content: @escaping () -> Content) {
        self.tooltip = tooltip
        self.content = content
    }

    public var body: some View {
        content()
            .padding(EdgeInsets(top: 3, leading: 6, bottom: 3, trailing: 6))
            .frame(maxWidth: .infinity, maxHeight: .infinity, alignment: .leading)
            .background(ObsidianTheme.cardSurface)
            .clipShape(RoundedRectangle(cornerRadius: 4, style: .continuous))
            .overlay(
                RoundedRectangle(cornerRadius: 4, style: .continuous)
                    .stroke(ObsidianTheme.hairlineBorder, lineWidth: 1)
            )
            .padding(EdgeInsets(top: 1.5, leading: 2, bottom: 1.5, trailing: 2))
            .clipped()
            .help(tooltip)
    }
}
