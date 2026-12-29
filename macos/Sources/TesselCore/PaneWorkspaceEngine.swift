import Foundation

/// Orientation of a binary split container inside the multi-pane workspace.
public enum SplitAxis: String, Codable, Equatable, Sendable {
    case horizontal = "Horizontal"
    case vertical = "Vertical"
}

/// Cardinal direction for spatial focus (Option+Arrows) and structural move (Option+Shift+Arrows).
public enum PaneDirection: String, Codable, Equatable, Sendable {
    case left = "Left"
    case right = "Right"
    case up = "Up"
    case down = "Down"
}

/// Serializable discriminated binary split-tree node matching C# `PaneNode` JSON schema identically.
public final class PaneNode: Codable, Equatable, @unchecked Sendable {
    public var kind: String
    public var paneId: String?
    public var deviceId: String?
    public var splitId: String?
    public var axis: SplitAxis
    public var ratio: Double
    public var first: PaneNode?
    public var second: PaneNode?

    public var isLeaf: Bool { kind.lowercased() == "leaf" }
    public var isSplit: Bool { kind.lowercased() == "split" }

    private enum CodingKeys: String, CodingKey {
        case kind, paneId, deviceId, splitId, axis, ratio, first, second
    }

    public init(
        kind: String = "leaf",
        paneId: String? = nil,
        deviceId: String? = nil,
        splitId: String? = nil,
        axis: SplitAxis = .horizontal,
        ratio: Double = 0.5,
        first: PaneNode? = nil,
        second: PaneNode? = nil
    ) {
        self.kind = kind
        self.paneId = paneId
        self.deviceId = deviceId
        self.splitId = splitId
        self.axis = axis
        self.ratio = ratio
        self.first = first
        self.second = second
    }

    public required init(from decoder: Decoder) throws {
        let c = try decoder.container(keyedBy: CodingKeys.self)
        self.kind = try c.decodeIfPresent(String.self, forKey: .kind) ?? "leaf"
        self.paneId = try c.decodeIfPresent(String.self, forKey: .paneId)
        self.deviceId = try c.decodeIfPresent(String.self, forKey: .deviceId)
        self.splitId = try c.decodeIfPresent(String.self, forKey: .splitId)
        self.axis = try c.decodeIfPresent(SplitAxis.self, forKey: .axis) ?? .horizontal
        self.ratio = try c.decodeIfPresent(Double.self, forKey: .ratio) ?? 0.5
        self.first = try c.decodeIfPresent(PaneNode.self, forKey: .first)
        self.second = try c.decodeIfPresent(PaneNode.self, forKey: .second)
    }

    public static func leaf(paneId: String, deviceId: String) -> PaneNode {
        PaneNode(kind: "leaf", paneId: paneId, deviceId: deviceId)
    }

    public static func split(splitId: String, axis: SplitAxis, ratio: Double, first: PaneNode, second: PaneNode) -> PaneNode {
        let safeRatio = ratio.isFinite
            ? min(max(ratio, PaneWorkspaceEngine.minSplitRatio), PaneWorkspaceEngine.maxSplitRatio)
            : 0.5
        return PaneNode(kind: "split", splitId: splitId, axis: axis, ratio: safeRatio, first: first, second: second)
    }

    public func deepClone() -> PaneNode {
        if isLeaf {
            return .leaf(paneId: paneId ?? "pane-1", deviceId: deviceId ?? PaneWorkspaceEngine.localDeviceId)
        }
        return .split(
            splitId: splitId ?? "split-1",
            axis: axis,
            ratio: ratio,
            first: first?.deepClone() ?? .leaf(paneId: "pane-1", deviceId: PaneWorkspaceEngine.localDeviceId),
            second: second?.deepClone() ?? .leaf(paneId: "pane-2", deviceId: PaneWorkspaceEngine.localDeviceId)
        )
    }

    public static func == (lhs: PaneNode, rhs: PaneNode) -> Bool {
        lhs.kind == rhs.kind &&
        lhs.paneId == rhs.paneId &&
        lhs.deviceId == rhs.deviceId &&
        lhs.splitId == rhs.splitId &&
        lhs.axis == rhs.axis &&
        abs(lhs.ratio - rhs.ratio) < 1e-9 &&
        lhs.first == rhs.first &&
        lhs.second == rhs.second
    }
}

/// Workspace tree snapshot persisted across launches and solved synchronously into rectangles.
public struct WorkspaceState: Codable, Equatable, Sendable {
    public var root: PaneNode
    public var focusedPaneId: String
    public var maximizedPaneId: String?

    public var showPaneHeaders: Bool {
        !(root.isLeaf && root.deviceId == PaneWorkspaceEngine.localDeviceId)
    }

    public init(
        root: PaneNode = .leaf(paneId: "pane-1", deviceId: PaneWorkspaceEngine.localDeviceId),
        focusedPaneId: String = "pane-1",
        maximizedPaneId: String? = nil
    ) {
        self.root = root
        self.focusedPaneId = focusedPaneId
        self.maximizedPaneId = maximizedPaneId
    }

    public static func createDefaultLocal() -> WorkspaceState {
        WorkspaceState(
            root: .leaf(paneId: "pane-1", deviceId: PaneWorkspaceEngine.localDeviceId),
            focusedPaneId: "pane-1",
            maximizedPaneId: nil
        )
    }

    public func deepClone() -> WorkspaceState {
        WorkspaceState(root: root.deepClone(), focusedPaneId: focusedPaneId, maximizedPaneId: maximizedPaneId)
    }
}

public struct PaneRect: Equatable, Sendable {
    public let paneId: String
    public let deviceId: String
    public let x: Double
    public let y: Double
    public let width: Double
    public let height: Double
    public let isFocused: Bool
    public let isMaximized: Bool

    public init(paneId: String, deviceId: String, x: Double, y: Double, width: Double, height: Double, isFocused: Bool, isMaximized: Bool) {
        self.paneId = paneId
        self.deviceId = deviceId
        self.x = x
        self.y = y
        self.width = width
        self.height = height
        self.isFocused = isFocused
        self.isMaximized = isMaximized
    }
}

public struct SplitterRect: Equatable, Sendable {
    public let splitId: String
    public let axis: SplitAxis
    public let x: Double
    public let y: Double
    public let width: Double
    public let height: Double
    public let parentX: Double
    public let parentY: Double
    public let parentWidth: Double
    public let parentHeight: Double

    public init(
        splitId: String,
        axis: SplitAxis,
        x: Double,
        y: Double,
        width: Double,
        height: Double,
        parentX: Double,
        parentY: Double,
        parentWidth: Double,
        parentHeight: Double
    ) {
        self.splitId = splitId
        self.axis = axis
        self.x = x
        self.y = y
        self.width = width
        self.height = height
        self.parentX = parentX
        self.parentY = parentY
        self.parentWidth = parentWidth
        self.parentHeight = parentHeight
    }
}

public struct WorkspaceLayoutPlan: Equatable, Sendable {
    public let panes: [PaneRect]
    public let splitters: [SplitterRect]
    public let showPaneHeaders: Bool

    public init(panes: [PaneRect], splitters: [SplitterRect], showPaneHeaders: Bool) {
        self.panes = panes
        self.splitters = splitters
        self.showPaneHeaders = showPaneHeaders
    }
}

/// Pure deterministic binary split-tree workspace engine matching C# `PaneWorkspaceEngine` identically.
public enum PaneWorkspaceEngine {
    public static let localDeviceId: String = "local"
    public static let minSplitRatio: Double = 0.15
    public static let maxSplitRatio: Double = 0.85
    public static let defaultResizeStep: Double = 0.05
    public static let splitterThickness: Double = 4.0
    public static let paneHeaderHeight: Double = 22.0

    public static func normalize(_ state: WorkspaceState?) -> WorkspaceState {
        guard let state else { return .createDefaultLocal() }
        var seenDevices = Set<String>()
        var paneCounter = 0
        var splitCounter = 0
        guard let sanitized = sanitizeNode(state.root, seenDevices: &seenDevices, paneCounter: &paneCounter, splitCounter: &splitCounter) else {
            return .createDefaultLocal()
        }

        let leaves = collectLeaves(sanitized)
        guard !leaves.isEmpty else { return .createDefaultLocal() }

        let focused = leaves.contains(where: { $0.paneId == state.focusedPaneId })
            ? state.focusedPaneId
            : (leaves[0].paneId ?? "pane-1")

        let maximized: String? = (state.maximizedPaneId != nil &&
                                  leaves.count > 1 &&
                                  leaves.contains(where: { $0.paneId == state.maximizedPaneId }))
            ? state.maximizedPaneId
            : nil

        return WorkspaceState(root: sanitized, focusedPaneId: focused, maximizedPaneId: maximized)
    }

    public static func computeLayout(state: WorkspaceState, width: Double, height: Double) -> WorkspaceLayoutPlan {
        let norm = normalize(state)
        let safeW = (width.isFinite && width > 0) ? width : 1.0
        let safeH = (height.isFinite && height > 0) ? height : 1.0

        if let maxId = norm.maximizedPaneId, let maxLeaf = findLeaf(in: norm.root, paneId: maxId) {
            let single = PaneRect(
                paneId: maxLeaf.paneId ?? maxId,
                deviceId: maxLeaf.deviceId ?? localDeviceId,
                x: 0.0,
                y: 0.0,
                width: safeW,
                height: safeH,
                isFocused: true,
                isMaximized: true
            )
            return WorkspaceLayoutPlan(panes: [single], splitters: [], showPaneHeaders: norm.showPaneHeaders)
        }

        var panes: [PaneRect] = []
        var splitters: [SplitterRect] = []
        layoutNode(norm.root, x: 0.0, y: 0.0, w: safeW, h: safeH, focusedPaneId: norm.focusedPaneId, panes: &panes, splitters: &splitters)
        return WorkspaceLayoutPlan(panes: panes, splitters: splitters, showPaneHeaders: norm.showPaneHeaders)
    }

    public static func openOrFocusDevice(
        state: WorkspaceState,
        deviceId: String,
        viewportWidth: Double,
        viewportHeight: Double,
        invertAxis: Bool = false
    ) -> WorkspaceState {
        let norm = normalize(state)
        let trimmed = deviceId.trimmingCharacters(in: .whitespacesAndNewlines)
        guard !trimmed.isEmpty else { return norm }

        if let existing = findLeaf(in: norm.root, deviceId: trimmed) {
            return WorkspaceState(root: norm.root.deepClone(), focusedPaneId: existing.paneId ?? norm.focusedPaneId, maximizedPaneId: nil)
        }

        let unmax = WorkspaceState(root: norm.root.deepClone(), focusedPaneId: norm.focusedPaneId, maximizedPaneId: nil)
        let layout = computeLayout(state: unmax, width: viewportWidth, height: viewportHeight)
        guard let focusedRect = layout.panes.first(where: { $0.paneId == unmax.focusedPaneId }) else { return unmax }

        var axis: SplitAxis = focusedRect.width >= focusedRect.height ? .horizontal : .vertical
        if invertAxis {
            axis = (axis == .horizontal) ? .vertical : .horizontal
        }

        let newPaneId = nextPaneId(in: unmax.root)
        let newSplitId = nextSplitId(in: unmax.root)
        let newLeaf = PaneNode.leaf(paneId: newPaneId, deviceId: trimmed)

        let updatedRoot = replaceLeaf(in: unmax.root, targetPaneId: unmax.focusedPaneId) { existingLeaf in
            PaneNode.split(splitId: newSplitId, axis: axis, ratio: 0.5, first: existingLeaf, second: newLeaf)
        }

        return WorkspaceState(root: updatedRoot, focusedPaneId: newPaneId, maximizedPaneId: nil)
    }

    public static func focusPane(state: WorkspaceState, paneId: String) -> WorkspaceState {
        let norm = normalize(state)
        guard findLeaf(in: norm.root, paneId: paneId) != nil else { return norm }
        return WorkspaceState(
            root: norm.root.deepClone(),
            focusedPaneId: paneId,
            maximizedPaneId: norm.maximizedPaneId == paneId ? paneId : nil
        )
    }

    public static func focusDirection(
        state: WorkspaceState,
        direction: PaneDirection,
        viewportWidth: Double,
        viewportHeight: Double
    ) -> WorkspaceState {
        let norm = normalize(state)
        let unmax = WorkspaceState(root: norm.root.deepClone(), focusedPaneId: norm.focusedPaneId, maximizedPaneId: nil)
        let layout = computeLayout(state: unmax, width: viewportWidth, height: viewportHeight)
        guard layout.panes.count > 1,
              let current = layout.panes.first(where: { $0.paneId == unmax.focusedPaneId }),
              let neighbor = findSpatialNeighbor(panes: layout.panes, current: current, direction: direction) else {
            return unmax
        }
        return WorkspaceState(root: unmax.root, focusedPaneId: neighbor.paneId, maximizedPaneId: nil)
    }

    public static func moveStructural(
        state: WorkspaceState,
        direction: PaneDirection,
        viewportWidth: Double,
        viewportHeight: Double
    ) -> WorkspaceState {
        let norm = normalize(state)
        let unmax = WorkspaceState(root: norm.root.deepClone(), focusedPaneId: norm.focusedPaneId, maximizedPaneId: nil)
        let leaves = collectLeaves(unmax.root)
        guard leaves.count > 1 else { return unmax }

        let targetAxis: SplitAxis = (direction == .left || direction == .right) ? .horizontal : .vertical
        let placeFirst = (direction == .left || direction == .up)

        // Case A: swap with sibling when parent axis aligns and direction points toward sibling
        if let (parent, focusedIsFirst) = findParentSplit(in: unmax.root, targetPaneId: unmax.focusedPaneId),
           parent.axis == targetAxis {
            let movingTowardSibling = (focusedIsFirst && !placeFirst) || (!focusedIsFirst && placeFirst)
            if movingTowardSibling, let splitId = parent.splitId {
                let swappedRoot = transformSplit(in: unmax.root, splitId: splitId) { split in
                    PaneNode.split(splitId: splitId, axis: split.axis, ratio: 1.0 - split.ratio, first: split.second!, second: split.first!)
                }
                return WorkspaceState(root: swappedRoot, focusedPaneId: unmax.focusedPaneId, maximizedPaneId: nil)
            }
        }

        // Case B: extract focused leaf and wrap spatial neighbor or root
        let layout = computeLayout(state: unmax, width: viewportWidth, height: viewportHeight)
        guard let currentRect = layout.panes.first(where: { $0.paneId == unmax.focusedPaneId }),
              let focusedLeaf = findLeaf(in: unmax.root, paneId: unmax.focusedPaneId)?.deepClone(),
              let remaining = removeLeaf(in: unmax.root, targetPaneId: unmax.focusedPaneId) else {
            return unmax
        }

        let neighbor = findSpatialNeighbor(panes: layout.panes, current: currentRect, direction: direction)
        let newSplitId = nextSplitId(in: unmax.root)
        let newRoot: PaneNode

        if let neighbor, findLeaf(in: remaining, paneId: neighbor.paneId) != nil {
            newRoot = replaceLeaf(in: remaining, targetPaneId: neighbor.paneId) { targetLeaf in
                placeFirst
                    ? PaneNode.split(splitId: newSplitId, axis: targetAxis, ratio: 0.5, first: focusedLeaf, second: targetLeaf)
                    : PaneNode.split(splitId: newSplitId, axis: targetAxis, ratio: 0.5, first: targetLeaf, second: focusedLeaf)
            }
        } else {
            newRoot = placeFirst
                ? PaneNode.split(splitId: newSplitId, axis: targetAxis, ratio: 0.5, first: focusedLeaf, second: remaining)
                : PaneNode.split(splitId: newSplitId, axis: targetAxis, ratio: 0.5, first: remaining, second: focusedLeaf)
        }

        return WorkspaceState(root: newRoot, focusedPaneId: unmax.focusedPaneId, maximizedPaneId: nil)
    }

    public static func resizeFocused(state: WorkspaceState, deltaRatio: Double) -> WorkspaceState {
        let norm = normalize(state)
        guard deltaRatio.isFinite, abs(deltaRatio) >= 1e-9, norm.maximizedPaneId == nil else { return norm }
        guard let (parent, focusedIsFirst) = findParentSplit(in: norm.root, targetPaneId: norm.focusedPaneId),
              let splitId = parent.splitId else {
            return norm
        }

        let signedDelta = focusedIsFirst ? deltaRatio : -deltaRatio
        let rounded = ((parent.ratio + signedDelta) * 10000.0).rounded(.toNearestOrEven) / 10000.0
        let clamped = min(max(rounded, minSplitRatio), maxSplitRatio)

        let updated = transformSplit(in: norm.root, splitId: splitId) { s in
            PaneNode.split(splitId: splitId, axis: s.axis, ratio: clamped, first: s.first!, second: s.second!)
        }
        return WorkspaceState(root: updated, focusedPaneId: norm.focusedPaneId, maximizedPaneId: nil)
    }

    public static func setSplitRatio(state: WorkspaceState, splitId: String, newRatio: Double) -> WorkspaceState {
        let norm = normalize(state)
        guard !splitId.isEmpty, newRatio.isFinite else { return norm }
        let clamped = min(max(newRatio, minSplitRatio), maxSplitRatio)
        let updated = transformSplit(in: norm.root, splitId: splitId) { s in
            PaneNode.split(splitId: splitId, axis: s.axis, ratio: clamped, first: s.first!, second: s.second!)
        }
        return WorkspaceState(root: updated, focusedPaneId: norm.focusedPaneId, maximizedPaneId: norm.maximizedPaneId)
    }

    public static func toggleMaximize(state: WorkspaceState) -> WorkspaceState {
        let norm = normalize(state)
        guard collectLeaves(norm.root).count > 1 else {
            return WorkspaceState(root: norm.root.deepClone(), focusedPaneId: norm.focusedPaneId, maximizedPaneId: nil)
        }
        let nextMax: String? = (norm.maximizedPaneId == nil) ? norm.focusedPaneId : nil
        return WorkspaceState(root: norm.root.deepClone(), focusedPaneId: norm.focusedPaneId, maximizedPaneId: nextMax)
    }

    public static func closeFocusedPane(state: WorkspaceState) -> WorkspaceState {
        let norm = normalize(state)
        return closePane(state: norm, paneId: norm.focusedPaneId)
    }

    public static func closePane(state: WorkspaceState, paneId: String) -> WorkspaceState {
        let norm = normalize(state)
        let leaves = collectLeaves(norm.root)
        guard let target = leaves.first(where: { $0.paneId == paneId }) else { return norm }

        if leaves.count <= 1 {
            if target.deviceId == localDeviceId {
                return norm
            }
            return .createDefaultLocal()
        }

        var nextFocus = norm.focusedPaneId
        if paneId == norm.focusedPaneId,
           let (parent, targetIsFirst) = findParentSplit(in: norm.root, targetPaneId: paneId) {
            let sibling = targetIsFirst ? parent.second! : parent.first!
            if let firstLeafId = collectLeaves(sibling).first?.paneId {
                nextFocus = firstLeafId
            }
        }

        guard let remaining = removeLeaf(in: norm.root, targetPaneId: paneId) else {
            return .createDefaultLocal()
        }
        let remainingLeaves = collectLeaves(remaining)
        if !remainingLeaves.contains(where: { $0.paneId == nextFocus }),
           let fallback = remainingLeaves.first?.paneId {
            nextFocus = fallback
        }

        return WorkspaceState(root: remaining, focusedPaneId: nextFocus, maximizedPaneId: nil)
    }

    public static func collectLeaves(_ root: PaneNode) -> [PaneNode] {
        var result: [PaneNode] = []
        collectLeavesCore(root, into: &result)
        return result
    }

    // ---- Internal Helpers ----

    private static func collectLeavesCore(_ node: PaneNode, into result: inout [PaneNode]) {
        if node.isLeaf {
            result.append(node)
            return
        }
        if let f = node.first { collectLeavesCore(f, into: &result) }
        if let s = node.second { collectLeavesCore(s, into: &result) }
    }

    private static func sanitizeNode(_ node: PaneNode, seenDevices: inout Set<String>, paneCounter: inout Int, splitCounter: inout Int) -> PaneNode? {
        if node.isLeaf {
            let rawDev = node.deviceId?.trimmingCharacters(in: .whitespacesAndNewlines) ?? ""
            let devId = rawDev.isEmpty ? localDeviceId : rawDev
            if !seenDevices.insert(devId).inserted {
                return nil
            }
            paneCounter += 1
            let rawPane = node.paneId?.trimmingCharacters(in: .whitespacesAndNewlines) ?? ""
            let pId = rawPane.isEmpty ? "pane-\(paneCounter)" : rawPane
            return .leaf(paneId: pId, deviceId: devId)
        }

        let first = node.first.flatMap { sanitizeNode($0, seenDevices: &seenDevices, paneCounter: &paneCounter, splitCounter: &splitCounter) }
        let second = node.second.flatMap { sanitizeNode($0, seenDevices: &seenDevices, paneCounter: &paneCounter, splitCounter: &splitCounter) }

        if first == nil && second == nil { return nil }
        if first == nil { return second }
        if second == nil { return first }

        splitCounter += 1
        let rawSplit = node.splitId?.trimmingCharacters(in: .whitespacesAndNewlines) ?? ""
        let sId = rawSplit.isEmpty ? "split-\(splitCounter)" : rawSplit
        return .split(splitId: sId, axis: node.axis, ratio: node.ratio, first: first!, second: second!)
    }

    private static func layoutNode(
        _ node: PaneNode,
        x: Double,
        y: Double,
        w: Double,
        h: Double,
        focusedPaneId: String,
        panes: inout [PaneRect],
        splitters: inout [SplitterRect]
    ) {
        if node.isLeaf {
            panes.append(PaneRect(
                paneId: node.paneId ?? "pane-1",
                deviceId: node.deviceId ?? localDeviceId,
                x: x,
                y: y,
                width: max(1.0, w),
                height: max(1.0, h),
                isFocused: node.paneId == focusedPaneId,
                isMaximized: false
            ))
            return
        }

        let ratio = min(max(node.ratio, minSplitRatio), maxSplitRatio)
        if node.axis == .horizontal {
            let avail = max(2.0, w - splitterThickness)
            let firstW = avail * ratio
            let secondW = max(1.0, avail - firstW)
            let splitX = x + firstW

            splitters.append(SplitterRect(
                splitId: node.splitId ?? "split-1",
                axis: .horizontal,
                x: splitX,
                y: y,
                width: splitterThickness,
                height: h,
                parentX: x,
                parentY: y,
                parentWidth: w,
                parentHeight: h
            ))
            layoutNode(node.first!, x: x, y: y, w: firstW, h: h, focusedPaneId: focusedPaneId, panes: &panes, splitters: &splitters)
            layoutNode(node.second!, x: splitX + splitterThickness, y: y, w: secondW, h: h, focusedPaneId: focusedPaneId, panes: &panes, splitters: &splitters)
        } else {
            let avail = max(2.0, h - splitterThickness)
            let firstH = avail * ratio
            let secondH = max(1.0, avail - firstH)
            let splitY = y + firstH

            splitters.append(SplitterRect(
                splitId: node.splitId ?? "split-1",
                axis: .vertical,
                x: x,
                y: splitY,
                width: w,
                height: splitterThickness,
                parentX: x,
                parentY: y,
                parentWidth: w,
                parentHeight: h
            ))
            layoutNode(node.first!, x: x, y: y, w: w, h: firstH, focusedPaneId: focusedPaneId, panes: &panes, splitters: &splitters)
            layoutNode(node.second!, x: x, y: splitY + splitterThickness, w: w, h: secondH, focusedPaneId: focusedPaneId, panes: &panes, splitters: &splitters)
        }
    }

    private static func findSpatialNeighbor(panes: [PaneRect], current: PaneRect, direction: PaneDirection) -> PaneRect? {
        let eps = 1.5
        let curCx = current.x + current.width / 2.0
        let curCy = current.y + current.height / 2.0
        let curRight = current.x + current.width
        let curBottom = current.y + current.height

        var best: PaneRect?
        var bestOverlaps = false
        var bestPrimaryDist = Double.greatestFiniteMagnitude
        var bestCenterDist = Double.greatestFiniteMagnitude

        for cand in panes {
            if cand.paneId == current.paneId { continue }
            let candRight = cand.x + cand.width
            let candBottom = cand.y + cand.height
            let candCx = cand.x + cand.width / 2.0
            let candCy = cand.y + cand.height / 2.0

            let primaryDist: Double
            let perpOverlap: Double

            switch direction {
            case .left:
                if candRight > current.x + eps { continue }
                primaryDist = max(0.0, current.x - candRight)
                perpOverlap = min(curBottom, candBottom) - max(current.y, cand.y)
            case .right:
                if cand.x < curRight - eps { continue }
                primaryDist = max(0.0, cand.x - curRight)
                perpOverlap = min(curBottom, candBottom) - max(current.y, cand.y)
            case .up:
                if candBottom > current.y + eps { continue }
                primaryDist = max(0.0, current.y - candBottom)
                perpOverlap = min(curRight, candRight) - max(current.x, cand.x)
            case .down:
                if cand.y < curBottom - eps { continue }
                primaryDist = max(0.0, cand.y - curBottom)
                perpOverlap = min(curRight, candRight) - max(current.x, cand.x)
            }

            let overlaps = perpOverlap > 0.5
            let dx = candCx - curCx
            let dy = candCy - curCy
            let centerDist = dx * dx + dy * dy

            let isBetter: Bool
            if let existingBest = best {
                if overlaps && !bestOverlaps {
                    isBetter = true
                } else if overlaps == bestOverlaps && primaryDist < bestPrimaryDist - 1e-6 {
                    isBetter = true
                } else if overlaps == bestOverlaps && abs(primaryDist - bestPrimaryDist) <= 1e-6 && centerDist < bestCenterDist - 1e-6 {
                    isBetter = true
                } else if overlaps == bestOverlaps && abs(primaryDist - bestPrimaryDist) <= 1e-6 && abs(centerDist - bestCenterDist) <= 1e-6 && cand.paneId < existingBest.paneId {
                    isBetter = true
                } else {
                    isBetter = false
                }
            } else {
                isBetter = true
            }

            if isBetter {
                best = cand
                bestOverlaps = overlaps
                bestPrimaryDist = primaryDist
                bestCenterDist = centerDist
            }
        }
        return best
    }

    private static func findLeaf(in node: PaneNode, paneId: String) -> PaneNode? {
        if node.isLeaf { return node.paneId == paneId ? node : nil }
        return findLeaf(in: node.first!, paneId: paneId) ?? findLeaf(in: node.second!, paneId: paneId)
    }

    private static func findLeaf(in node: PaneNode, deviceId: String) -> PaneNode? {
        if node.isLeaf { return node.deviceId == deviceId ? node : nil }
        return findLeaf(in: node.first!, deviceId: deviceId) ?? findLeaf(in: node.second!, deviceId: deviceId)
    }

    private static func findParentSplit(in node: PaneNode, targetPaneId: String) -> (PaneNode, Bool)? {
        if node.isLeaf { return nil }
        if node.first!.isLeaf && node.first!.paneId == targetPaneId { return (node, true) }
        if node.second!.isLeaf && node.second!.paneId == targetPaneId { return (node, false) }
        return findParentSplit(in: node.first!, targetPaneId: targetPaneId)
            ?? findParentSplit(in: node.second!, targetPaneId: targetPaneId)
    }

    private static func replaceLeaf(in node: PaneNode, targetPaneId: String, replacement: (PaneNode) -> PaneNode) -> PaneNode {
        if node.isLeaf {
            return node.paneId == targetPaneId ? replacement(node.deepClone()) : node.deepClone()
        }
        return .split(
            splitId: node.splitId ?? "split-1",
            axis: node.axis,
            ratio: node.ratio,
            first: replaceLeaf(in: node.first!, targetPaneId: targetPaneId, replacement: replacement),
            second: replaceLeaf(in: node.second!, targetPaneId: targetPaneId, replacement: replacement)
        )
    }

    private static func removeLeaf(in node: PaneNode, targetPaneId: String) -> PaneNode? {
        if node.isLeaf {
            return node.paneId == targetPaneId ? nil : node.deepClone()
        }
        let first = removeLeaf(in: node.first!, targetPaneId: targetPaneId)
        let second = removeLeaf(in: node.second!, targetPaneId: targetPaneId)
        if first == nil { return second }
        if second == nil { return first }
        return .split(splitId: node.splitId ?? "split-1", axis: node.axis, ratio: node.ratio, first: first!, second: second!)
    }

    private static func transformSplit(in node: PaneNode, splitId: String, transform: (PaneNode) -> PaneNode) -> PaneNode {
        if node.isLeaf { return node.deepClone() }
        let mapped = PaneNode.split(
            splitId: node.splitId ?? "split-1",
            axis: node.axis,
            ratio: node.ratio,
            first: transformSplit(in: node.first!, splitId: splitId, transform: transform),
            second: transformSplit(in: node.second!, splitId: splitId, transform: transform)
        )
        return mapped.splitId == splitId ? transform(mapped) : mapped
    }

    private static func nextPaneId(in root: PaneNode) -> String {
        var maxNum = 0
        for leaf in collectLeaves(root) {
            if let id = leaf.paneId, id.hasPrefix("pane-"), let n = Int(id.dropFirst(5)), n > maxNum {
                maxNum = n
            }
        }
        return "pane-\(maxNum + 1)"
    }

    private static func nextSplitId(in root: PaneNode) -> String {
        var maxNum = 0
        scanSplitIds(root, maxNum: &maxNum)
        return "split-\(maxNum + 1)"
    }

    private static func scanSplitIds(_ node: PaneNode, maxNum: inout Int) {
        if node.isLeaf { return }
        if let id = node.splitId, id.hasPrefix("split-"), let n = Int(id.dropFirst(6)), n > maxNum {
            maxNum = n
        }
        if let f = node.first { scanSplitIds(f, maxNum: &maxNum) }
        if let s = node.second { scanSplitIds(s, maxNum: &maxNum) }
    }
}
