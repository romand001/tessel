using System.Globalization;
using System.Text.Json.Serialization;

namespace Tessel.Core;

/// <summary>
/// Orientation of a binary split container inside the multi-pane workspace.
/// </summary>
[JsonConverter(typeof(JsonStringEnumConverter<SplitAxis>))]
public enum SplitAxis
{
    /// <summary>Left / Right side-by-side split.</summary>
    Horizontal,

    /// <summary>Top / Bottom stacked split.</summary>
    Vertical
}

/// <summary>
/// Cardinal direction for spatial focus (Alt+Arrows) and structural move (Alt+Shift+Arrows).
/// </summary>
[JsonConverter(typeof(JsonStringEnumConverter<PaneDirection>))]
public enum PaneDirection
{
    Left,
    Right,
    Up,
    Down
}

/// <summary>
/// Serializable discriminated binary split-tree node representing either a device leaf or a split container.
/// </summary>
public sealed class PaneNode
{
    public string Kind { get; set; } = "leaf";
    public string? PaneId { get; set; }
    public string? DeviceId { get; set; }
    public string? SplitId { get; set; }
    public SplitAxis Axis { get; set; } = SplitAxis.Horizontal;
    public double Ratio { get; set; } = 0.5;
    public PaneNode? First { get; set; }
    public PaneNode? Second { get; set; }

    [JsonIgnore]
    public bool IsLeaf => string.Equals(Kind, "leaf", StringComparison.OrdinalIgnoreCase);

    [JsonIgnore]
    public bool IsSplit => string.Equals(Kind, "split", StringComparison.OrdinalIgnoreCase);

    public static PaneNode Leaf(string paneId, string deviceId) => new()
    {
        Kind = "leaf",
        PaneId = paneId,
        DeviceId = deviceId
    };

    public static PaneNode Split(string splitId, SplitAxis axis, double ratio, PaneNode first, PaneNode second) => new()
    {
        Kind = "split",
        SplitId = splitId,
        Axis = axis,
        Ratio = Math.Clamp(double.IsFinite(ratio) ? ratio : 0.5, PaneWorkspaceEngine.MinSplitRatio, PaneWorkspaceEngine.MaxSplitRatio),
        First = first,
        Second = second
    };

    public PaneNode DeepClone() => IsLeaf
        ? Leaf(PaneId ?? "pane-1", DeviceId ?? PaneWorkspaceEngine.LocalDeviceId)
        : Split(
            SplitId ?? "split-1",
            Axis,
            Ratio,
            First?.DeepClone() ?? Leaf("pane-1", PaneWorkspaceEngine.LocalDeviceId),
            Second?.DeepClone() ?? Leaf("pane-2", PaneWorkspaceEngine.LocalDeviceId));
}

/// <summary>
/// Immutable-style workspace tree snapshot persisted across launches and solved synchronously into rects.
/// </summary>
public sealed class WorkspaceState
{
    public PaneNode Root { get; set; } = PaneNode.Leaf("pane-1", PaneWorkspaceEngine.LocalDeviceId);
    public string FocusedPaneId { get; set; } = "pane-1";
    public string? MaximizedPaneId { get; set; }

    [JsonIgnore]
    public bool ShowPaneHeaders =>
        !(Root.IsLeaf && string.Equals(Root.DeviceId, PaneWorkspaceEngine.LocalDeviceId, StringComparison.Ordinal));

    public static WorkspaceState CreateDefaultLocal() => new()
    {
        Root = PaneNode.Leaf("pane-1", PaneWorkspaceEngine.LocalDeviceId),
        FocusedPaneId = "pane-1",
        MaximizedPaneId = null
    };

    public WorkspaceState DeepClone() => new()
    {
        Root = Root.DeepClone(),
        FocusedPaneId = FocusedPaneId,
        MaximizedPaneId = MaximizedPaneId
    };
}

/// <summary>
/// Allocated rectangle for one leaf pane inside the workspace viewport.
/// </summary>
public readonly record struct PaneRect(
    string PaneId,
    string DeviceId,
    double X,
    double Y,
    double Width,
    double Height,
    bool IsFocused,
    bool IsMaximized);

/// <summary>
/// Allocated rectangle for a draggable splitter gutter separating two sibling subtrees.
/// </summary>
public readonly record struct SplitterRect(
    string SplitId,
    SplitAxis Axis,
    double X,
    double Y,
    double Width,
    double Height,
    double ParentX,
    double ParentY,
    double ParentWidth,
    double ParentHeight);

/// <summary>
/// Computed layout plan containing all visible pane rectangles, splitter gutters, and header visibility.
/// </summary>
public sealed record WorkspaceLayoutPlan(
    IReadOnlyList<PaneRect> Panes,
    IReadOnlyList<SplitterRect> Splitters,
    bool ShowPaneHeaders);

/// <summary>
/// Pure deterministic binary split-tree workspace engine shared across Windows (C#) and macOS (Swift).
/// </summary>
public static class PaneWorkspaceEngine
{
    public const string LocalDeviceId = "local";
    public const double MinSplitRatio = 0.15;
    public const double MaxSplitRatio = 0.85;
    public const double DefaultResizeStep = 0.05;
    public const double SplitterThickness = 4.0;
    public const double PaneHeaderHeight = 22.0;

    /// <summary>
    /// Normalizes any persisted or untrusted workspace tree into a valid state with clamped ratios,
    /// unique device IDs, and valid focused/maximized pane IDs.
    /// </summary>
    public static WorkspaceState Normalize(WorkspaceState? state)
    {
        if (state?.Root is null)
        {
            return WorkspaceState.CreateDefaultLocal();
        }

        var seenDevices = new HashSet<string>(StringComparer.Ordinal);
        int paneCounter = 0;
        int splitCounter = 0;
        PaneNode? sanitized = SanitizeNode(state.Root, seenDevices, ref paneCounter, ref splitCounter);
        if (sanitized is null)
        {
            return WorkspaceState.CreateDefaultLocal();
        }

        var leaves = CollectLeaves(sanitized);
        if (leaves.Count == 0)
        {
            return WorkspaceState.CreateDefaultLocal();
        }

        string focused = leaves.Any(l => l.PaneId == state.FocusedPaneId)
            ? state.FocusedPaneId
            : leaves[0].PaneId!;

        string? maximized = state.MaximizedPaneId is not null &&
                            leaves.Count > 1 &&
                            leaves.Any(l => l.PaneId == state.MaximizedPaneId)
            ? state.MaximizedPaneId
            : null;

        return new WorkspaceState
        {
            Root = sanitized,
            FocusedPaneId = focused,
            MaximizedPaneId = maximized
        };
    }

    /// <summary>
    /// Computes pixel-exact rectangles for all visible panes and splitters within the given surface bounds.
    /// </summary>
    public static WorkspaceLayoutPlan ComputeLayout(WorkspaceState state, double width, double height)
    {
        WorkspaceState norm = Normalize(state);
        double safeW = double.IsFinite(width) && width > 0 ? width : 1.0;
        double safeH = double.IsFinite(height) && height > 0 ? height : 1.0;

        if (norm.MaximizedPaneId is not null)
        {
            PaneNode? maxLeaf = FindLeafByPaneId(norm.Root, norm.MaximizedPaneId);
            if (maxLeaf is not null)
            {
                var single = new PaneRect(
                    maxLeaf.PaneId!,
                    maxLeaf.DeviceId!,
                    0.0,
                    0.0,
                    safeW,
                    safeH,
                    IsFocused: true,
                    IsMaximized: true);
                return new WorkspaceLayoutPlan([single], Array.Empty<SplitterRect>(), norm.ShowPaneHeaders);
            }
        }

        var panes = new List<PaneRect>();
        var splitters = new List<SplitterRect>();
        LayoutNode(norm.Root, 0.0, 0.0, safeW, safeH, norm.FocusedPaneId, panes, splitters);
        return new WorkspaceLayoutPlan(panes, splitters, norm.ShowPaneHeaders);
    }

    /// <summary>
    /// Opens a device by auto-splitting the focused pane along its longer axis (or inverted axis if requested),
    /// or focuses its existing pane if that device is already open in the workspace.
    /// </summary>
    public static WorkspaceState OpenOrFocusDevice(
        WorkspaceState state,
        string deviceId,
        double viewportWidth,
        double viewportHeight,
        bool invertAxis = false)
    {
        WorkspaceState norm = Normalize(state);
        if (string.IsNullOrWhiteSpace(deviceId))
        {
            return norm;
        }

        // Prevent duplicates: focus existing pane if device is already open
        PaneNode? existing = FindLeafByDeviceId(norm.Root, deviceId);
        if (existing is not null)
        {
            return new WorkspaceState
            {
                Root = norm.Root.DeepClone(),
                FocusedPaneId = existing.PaneId!,
                MaximizedPaneId = null
            };
        }

        // Determine split axis from the focused pane's unmaximized rectangle
        WorkspaceState unmax = new()
        {
            Root = norm.Root.DeepClone(),
            FocusedPaneId = norm.FocusedPaneId,
            MaximizedPaneId = null
        };
        WorkspaceLayoutPlan layout = ComputeLayout(unmax, viewportWidth, viewportHeight);
        PaneRect focusedRect = layout.Panes.First(p => p.PaneId == unmax.FocusedPaneId);

        SplitAxis axis = focusedRect.Width >= focusedRect.Height
            ? SplitAxis.Horizontal
            : SplitAxis.Vertical;
        if (invertAxis)
        {
            axis = axis == SplitAxis.Horizontal ? SplitAxis.Vertical : SplitAxis.Horizontal;
        }

        string newPaneId = NextPaneId(unmax.Root);
        string newSplitId = NextSplitId(unmax.Root);
        PaneNode newLeaf = PaneNode.Leaf(newPaneId, deviceId);

        PaneNode updatedRoot = ReplaceLeaf(
            unmax.Root,
            unmax.FocusedPaneId,
            existingLeaf => PaneNode.Split(newSplitId, axis, 0.5, existingLeaf, newLeaf));

        return new WorkspaceState
        {
            Root = updatedRoot,
            FocusedPaneId = newPaneId,
            MaximizedPaneId = null
        };
    }

    /// <summary>
    /// Moves focus directly to a specific pane ID (e.g., on pointer click).
    /// </summary>
    public static WorkspaceState FocusPane(WorkspaceState state, string paneId)
    {
        WorkspaceState norm = Normalize(state);
        if (FindLeafByPaneId(norm.Root, paneId) is null)
        {
            return norm;
        }

        return new WorkspaceState
        {
            Root = norm.Root.DeepClone(),
            FocusedPaneId = paneId,
            MaximizedPaneId = norm.MaximizedPaneId == paneId ? paneId : null
        };
    }

    /// <summary>
    /// Moves focus to the spatially nearest neighbor pane in the given direction (auto-unmaximizing if maximized).
    /// </summary>
    public static WorkspaceState FocusDirection(
        WorkspaceState state,
        PaneDirection direction,
        double viewportWidth,
        double viewportHeight)
    {
        WorkspaceState norm = Normalize(state);
        WorkspaceState unmax = new()
        {
            Root = norm.Root.DeepClone(),
            FocusedPaneId = norm.FocusedPaneId,
            MaximizedPaneId = null
        };

        WorkspaceLayoutPlan layout = ComputeLayout(unmax, viewportWidth, viewportHeight);
        if (layout.Panes.Count <= 1)
        {
            return unmax;
        }

        PaneRect current = layout.Panes.First(p => p.PaneId == unmax.FocusedPaneId);
        PaneRect? neighbor = FindSpatialNeighbor(layout.Panes, current, direction);
        if (neighbor is null)
        {
            return unmax;
        }

        return new WorkspaceState
        {
            Root = unmax.Root,
            FocusedPaneId = neighbor.Value.PaneId,
            MaximizedPaneId = null
        };
    }

    /// <summary>
    /// Structurally moves the focused pane in the given direction (i3/tiling-WM style):
    /// swaps with an adjacent sibling along the parent split axis, or extracts and re-splits
    /// along the target direction so side-by-side panes can become stacked (and vice versa).
    /// </summary>
    public static WorkspaceState MoveStructural(
        WorkspaceState state,
        PaneDirection direction,
        double viewportWidth,
        double viewportHeight)
    {
        WorkspaceState norm = Normalize(state);
        WorkspaceState unmax = new()
        {
            Root = norm.Root.DeepClone(),
            FocusedPaneId = norm.FocusedPaneId,
            MaximizedPaneId = null
        };

        var leaves = CollectLeaves(unmax.Root);
        if (leaves.Count <= 1)
        {
            return unmax;
        }

        SplitAxis targetAxis = direction is PaneDirection.Left or PaneDirection.Right
            ? SplitAxis.Horizontal
            : SplitAxis.Vertical;
        bool placeFirst = direction is PaneDirection.Left or PaneDirection.Up;

        // Case A: Immediate parent split aligns with direction and points toward sibling -> swap sibling order
        if (TryFindParentSplit(unmax.Root, unmax.FocusedPaneId, out PaneNode? parent, out bool focusedIsFirst) &&
            parent is not null &&
            parent.Axis == targetAxis)
        {
            bool movingTowardSibling = (focusedIsFirst && !placeFirst) || (!focusedIsFirst && placeFirst);
            if (movingTowardSibling)
            {
                PaneNode swappedRoot = TransformSplit(unmax.Root, parent.SplitId!, split =>
                    PaneNode.Split(split.SplitId!, split.Axis, 1.0 - split.Ratio, split.Second!, split.First!));

                return new WorkspaceState
                {
                    Root = swappedRoot,
                    FocusedPaneId = unmax.FocusedPaneId,
                    MaximizedPaneId = null
                };
            }
        }

        // Case B: Cross-axis or outer-edge move -> extract focused leaf and re-split neighbor or root
        WorkspaceLayoutPlan layout = ComputeLayout(unmax, viewportWidth, viewportHeight);
        PaneRect currentRect = layout.Panes.First(p => p.PaneId == unmax.FocusedPaneId);
        PaneRect? neighbor = FindSpatialNeighbor(layout.Panes, currentRect, direction);

        PaneNode focusedLeaf = FindLeafByPaneId(unmax.Root, unmax.FocusedPaneId)!.DeepClone();
        PaneNode? remaining = RemoveLeaf(unmax.Root, unmax.FocusedPaneId);
        if (remaining is null)
        {
            return unmax;
        }

        string newSplitId = NextSplitId(unmax.Root);
        PaneNode newRoot;

        if (neighbor is not null && FindLeafByPaneId(remaining, neighbor.Value.PaneId) is not null)
        {
            // Wrap the spatial neighbor in the target axis with focusedLeaf positioned on the direction side
            newRoot = ReplaceLeaf(
                remaining,
                neighbor.Value.PaneId,
                targetLeaf => placeFirst
                    ? PaneNode.Split(newSplitId, targetAxis, 0.5, focusedLeaf, targetLeaf)
                    : PaneNode.Split(newSplitId, targetAxis, 0.5, targetLeaf, focusedLeaf));
        }
        else
        {
            // Lift to root edge in the target direction (e.g. [A | B] + Alt+Shift+Up -> [B / A])
            newRoot = placeFirst
                ? PaneNode.Split(newSplitId, targetAxis, 0.5, focusedLeaf, remaining)
                : PaneNode.Split(newSplitId, targetAxis, 0.5, remaining, focusedLeaf);
        }

        return new WorkspaceState
        {
            Root = newRoot,
            FocusedPaneId = unmax.FocusedPaneId,
            MaximizedPaneId = null
        };
    }

    /// <summary>
    /// Grows (positive delta) or shrinks (negative delta) the focused pane along its immediate parent split axis.
    /// </summary>
    public static WorkspaceState ResizeFocused(WorkspaceState state, double deltaRatio)
    {
        WorkspaceState norm = Normalize(state);
        if (!double.IsFinite(deltaRatio) || Math.Abs(deltaRatio) < 1e-9 || norm.MaximizedPaneId is not null)
        {
            return norm;
        }

        if (!TryFindParentSplit(norm.Root, norm.FocusedPaneId, out PaneNode? parent, out bool focusedIsFirst) ||
            parent is null)
        {
            return norm;
        }

        double signedDelta = focusedIsFirst ? deltaRatio : -deltaRatio;
        double clamped = Math.Clamp(Math.Round((parent.Ratio + signedDelta) * 10000.0) / 10000.0, MinSplitRatio, MaxSplitRatio);

        PaneNode updated = TransformSplit(norm.Root, parent.SplitId!, s =>
            PaneNode.Split(s.SplitId!, s.Axis, clamped, s.First!, s.Second!));

        return new WorkspaceState
        {
            Root = updated,
            FocusedPaneId = norm.FocusedPaneId,
            MaximizedPaneId = null
        };
    }

    /// <summary>
    /// Sets a split container's ratio directly (e.g., via mouse splitter drag), clamped to [0.15, 0.85].
    /// </summary>
    public static WorkspaceState SetSplitRatio(WorkspaceState state, string splitId, double newRatio)
    {
        WorkspaceState norm = Normalize(state);
        if (string.IsNullOrWhiteSpace(splitId) || !double.IsFinite(newRatio))
        {
            return norm;
        }

        double clamped = Math.Clamp(newRatio, MinSplitRatio, MaxSplitRatio);
        PaneNode updated = TransformSplit(norm.Root, splitId, s =>
            PaneNode.Split(s.SplitId!, s.Axis, clamped, s.First!, s.Second!));

        return new WorkspaceState
        {
            Root = updated,
            FocusedPaneId = norm.FocusedPaneId,
            MaximizedPaneId = norm.MaximizedPaneId
        };
    }

    /// <summary>
    /// Toggles maximize/restore on the currently focused pane (no-op when only a single pane exists).
    /// </summary>
    public static WorkspaceState ToggleMaximize(WorkspaceState state)
    {
        WorkspaceState norm = Normalize(state);
        if (CollectLeaves(norm.Root).Count <= 1)
        {
            return new WorkspaceState
            {
                Root = norm.Root.DeepClone(),
                FocusedPaneId = norm.FocusedPaneId,
                MaximizedPaneId = null
            };
        }

        string? nextMax = norm.MaximizedPaneId is null ? norm.FocusedPaneId : null;
        return new WorkspaceState
        {
            Root = norm.Root.DeepClone(),
            FocusedPaneId = norm.FocusedPaneId,
            MaximizedPaneId = nextMax
        };
    }

    /// <summary>
    /// Closes the focused pane (collapsing its parent split and focusing the sibling);
    /// on the last remaining pane, a remote device falls back to Local and a lone Local pane is a no-op.
    /// </summary>
    public static WorkspaceState CloseFocusedPane(WorkspaceState state) =>
        ClosePane(state, Normalize(state).FocusedPaneId);

    /// <summary>
    /// Closes a specific pane by ID using the same sibling-focus and last-pane Local fallback rules.
    /// </summary>
    public static WorkspaceState ClosePane(WorkspaceState state, string paneId)
    {
        WorkspaceState norm = Normalize(state);
        var leaves = CollectLeaves(norm.Root);
        PaneNode? target = leaves.FirstOrDefault(l => l.PaneId == paneId);
        if (target is null)
        {
            return norm;
        }

        if (leaves.Count <= 1)
        {
            if (string.Equals(target.DeviceId, LocalDeviceId, StringComparison.Ordinal))
            {
                return norm;
            }

            return new WorkspaceState
            {
                Root = PaneNode.Leaf("pane-1", LocalDeviceId),
                FocusedPaneId = "pane-1",
                MaximizedPaneId = null
            };
        }

        // Prefer focusing the immediate sibling subtree's first leaf when closing the focused pane
        string nextFocus = norm.FocusedPaneId;
        if (paneId == norm.FocusedPaneId &&
            TryFindParentSplit(norm.Root, paneId, out PaneNode? parent, out bool targetIsFirst) &&
            parent is not null)
        {
            PaneNode sibling = targetIsFirst ? parent.Second! : parent.First!;
            nextFocus = CollectLeaves(sibling)[0].PaneId!;
        }

        PaneNode? remaining = RemoveLeaf(norm.Root, paneId);
        if (remaining is null)
        {
            return WorkspaceState.CreateDefaultLocal();
        }

        var remainingLeaves = CollectLeaves(remaining);
        if (!remainingLeaves.Any(l => l.PaneId == nextFocus))
        {
            nextFocus = remainingLeaves[0].PaneId!;
        }

        return new WorkspaceState
        {
            Root = remaining,
            FocusedPaneId = nextFocus,
            MaximizedPaneId = null
        };
    }

    /// <summary>
    /// Returns all leaf nodes in deterministic left-to-right / top-to-bottom DFS order.
    /// </summary>
    public static IReadOnlyList<PaneNode> CollectLeaves(PaneNode root)
    {
        var list = new List<PaneNode>();
        CollectLeavesCore(root, list);
        return list;
    }

    // ---- Internal Tree & Geometry Helpers ----

    private static void CollectLeavesCore(PaneNode node, List<PaneNode> list)
    {
        if (node.IsLeaf)
        {
            list.Add(node);
            return;
        }

        if (node.First is not null) CollectLeavesCore(node.First, list);
        if (node.Second is not null) CollectLeavesCore(node.Second, list);
    }

    private static PaneNode? SanitizeNode(PaneNode node, HashSet<string> seenDevices, ref int paneCounter, ref int splitCounter)
    {
        if (node.IsLeaf)
        {
            string deviceId = string.IsNullOrWhiteSpace(node.DeviceId) ? LocalDeviceId : node.DeviceId.Trim();
            if (!seenDevices.Add(deviceId))
            {
                return null;
            }

            paneCounter++;
            string paneId = string.IsNullOrWhiteSpace(node.PaneId) ? $"pane-{paneCounter}" : node.PaneId.Trim();
            return PaneNode.Leaf(paneId, deviceId);
        }

        PaneNode? first = node.First is not null ? SanitizeNode(node.First, seenDevices, ref paneCounter, ref splitCounter) : null;
        PaneNode? second = node.Second is not null ? SanitizeNode(node.Second, seenDevices, ref paneCounter, ref splitCounter) : null;

        if (first is null && second is null) return null;
        if (first is null) return second;
        if (second is null) return first;

        splitCounter++;
        string splitId = string.IsNullOrWhiteSpace(node.SplitId) ? $"split-{splitCounter}" : node.SplitId.Trim();
        SplitAxis axis = Enum.IsDefined(node.Axis) ? node.Axis : SplitAxis.Horizontal;
        double ratio = double.IsFinite(node.Ratio) ? Math.Clamp(node.Ratio, MinSplitRatio, MaxSplitRatio) : 0.5;
        return PaneNode.Split(splitId, axis, ratio, first, second);
    }

    private static void LayoutNode(
        PaneNode node,
        double x,
        double y,
        double w,
        double h,
        string focusedPaneId,
        List<PaneRect> panes,
        List<SplitterRect> splitters)
    {
        if (node.IsLeaf)
        {
            panes.Add(new PaneRect(
                node.PaneId!,
                node.DeviceId!,
                x,
                y,
                Math.Max(1.0, w),
                Math.Max(1.0, h),
                IsFocused: node.PaneId == focusedPaneId,
                IsMaximized: false));
            return;
        }

        double ratio = Math.Clamp(node.Ratio, MinSplitRatio, MaxSplitRatio);
        if (node.Axis == SplitAxis.Horizontal)
        {
            double avail = Math.Max(2.0, w - SplitterThickness);
            double firstW = avail * ratio;
            double secondW = Math.Max(1.0, avail - firstW);
            double splitX = x + firstW;

            splitters.Add(new SplitterRect(node.SplitId!, SplitAxis.Horizontal, splitX, y, SplitterThickness, h, x, y, w, h));
            LayoutNode(node.First!, x, y, firstW, h, focusedPaneId, panes, splitters);
            LayoutNode(node.Second!, splitX + SplitterThickness, y, secondW, h, focusedPaneId, panes, splitters);
        }
        else
        {
            double avail = Math.Max(2.0, h - SplitterThickness);
            double firstH = avail * ratio;
            double secondH = Math.Max(1.0, avail - firstH);
            double splitY = y + firstH;

            splitters.Add(new SplitterRect(node.SplitId!, SplitAxis.Vertical, x, splitY, w, SplitterThickness, x, y, w, h));
            LayoutNode(node.First!, x, y, w, firstH, focusedPaneId, panes, splitters);
            LayoutNode(node.Second!, x, splitY + SplitterThickness, w, secondH, focusedPaneId, panes, splitters);
        }
    }

    private static PaneRect? FindSpatialNeighbor(IReadOnlyList<PaneRect> panes, PaneRect current, PaneDirection direction)
    {
        const double eps = 1.5;
        double curCx = current.X + current.Width / 2.0;
        double curCy = current.Y + current.Height / 2.0;
        double curRight = current.X + current.Width;
        double curBottom = current.Y + current.Height;

        PaneRect? best = null;
        bool bestOverlaps = false;
        double bestPrimaryDist = double.MaxValue;
        double bestCenterDist = double.MaxValue;

        foreach (PaneRect cand in panes)
        {
            if (cand.PaneId == current.PaneId) continue;

            double candRight = cand.X + cand.Width;
            double candBottom = cand.Y + cand.Height;
            double candCx = cand.X + cand.Width / 2.0;
            double candCy = cand.Y + cand.Height / 2.0;

            double primaryDist;
            double perpOverlap;

            switch (direction)
            {
                case PaneDirection.Left:
                    if (candRight > current.X + eps) continue;
                    primaryDist = Math.Max(0.0, current.X - candRight);
                    perpOverlap = Math.Min(curBottom, candBottom) - Math.Max(current.Y, cand.Y);
                    break;
                case PaneDirection.Right:
                    if (cand.X < curRight - eps) continue;
                    primaryDist = Math.Max(0.0, cand.X - curRight);
                    perpOverlap = Math.Min(curBottom, candBottom) - Math.Max(current.Y, cand.Y);
                    break;
                case PaneDirection.Up:
                    if (candBottom > current.Y + eps) continue;
                    primaryDist = Math.Max(0.0, current.Y - candBottom);
                    perpOverlap = Math.Min(curRight, candRight) - Math.Max(current.X, cand.X);
                    break;
                case PaneDirection.Down:
                    if (cand.Y < curBottom - eps) continue;
                    primaryDist = Math.Max(0.0, cand.Y - curBottom);
                    perpOverlap = Math.Min(curRight, candRight) - Math.Max(current.X, cand.X);
                    break;
                default:
                    continue;
            }

            bool overlaps = perpOverlap > 0.5;
            double dx = candCx - curCx;
            double dy = candCy - curCy;
            double centerDist = dx * dx + dy * dy;

            bool isBetter = best is null ||
                            (overlaps && !bestOverlaps) ||
                            (overlaps == bestOverlaps && primaryDist < bestPrimaryDist - 1e-6) ||
                            (overlaps == bestOverlaps && Math.Abs(primaryDist - bestPrimaryDist) <= 1e-6 && centerDist < bestCenterDist - 1e-6) ||
                            (overlaps == bestOverlaps && Math.Abs(primaryDist - bestPrimaryDist) <= 1e-6 && Math.Abs(centerDist - bestCenterDist) <= 1e-6 && string.CompareOrdinal(cand.PaneId, best.Value.PaneId) < 0);

            if (isBetter)
            {
                best = cand;
                bestOverlaps = overlaps;
                bestPrimaryDist = primaryDist;
                bestCenterDist = centerDist;
            }
        }

        return best;
    }

    private static PaneNode? FindLeafByPaneId(PaneNode node, string paneId)
    {
        if (node.IsLeaf)
        {
            return node.PaneId == paneId ? node : null;
        }
        return FindLeafByPaneId(node.First!, paneId) ?? FindLeafByPaneId(node.Second!, paneId);
    }

    private static PaneNode? FindLeafByDeviceId(PaneNode node, string deviceId)
    {
        if (node.IsLeaf)
        {
            return string.Equals(node.DeviceId, deviceId, StringComparison.Ordinal) ? node : null;
        }
        return FindLeafByDeviceId(node.First!, deviceId) ?? FindLeafByDeviceId(node.Second!, deviceId);
    }

    private static bool TryFindParentSplit(PaneNode node, string targetPaneId, out PaneNode? parent, out bool targetIsFirst)
    {
        if (node.IsLeaf)
        {
            parent = null;
            targetIsFirst = false;
            return false;
        }

        if (node.First!.IsLeaf && node.First.PaneId == targetPaneId)
        {
            parent = node;
            targetIsFirst = true;
            return true;
        }

        if (node.Second!.IsLeaf && node.Second.PaneId == targetPaneId)
        {
            parent = node;
            targetIsFirst = false;
            return true;
        }

        if (TryFindParentSplit(node.First, targetPaneId, out parent, out targetIsFirst))
        {
            return true;
        }

        return TryFindParentSplit(node.Second, targetPaneId, out parent, out targetIsFirst);
    }

    private static PaneNode ReplaceLeaf(PaneNode node, string targetPaneId, Func<PaneNode, PaneNode> replacement)
    {
        if (node.IsLeaf)
        {
            return node.PaneId == targetPaneId ? replacement(node.DeepClone()) : node.DeepClone();
        }

        return PaneNode.Split(
            node.SplitId!,
            node.Axis,
            node.Ratio,
            ReplaceLeaf(node.First!, targetPaneId, replacement),
            ReplaceLeaf(node.Second!, targetPaneId, replacement));
    }

    private static PaneNode? RemoveLeaf(PaneNode node, string targetPaneId)
    {
        if (node.IsLeaf)
        {
            return node.PaneId == targetPaneId ? null : node.DeepClone();
        }

        PaneNode? first = RemoveLeaf(node.First!, targetPaneId);
        PaneNode? second = RemoveLeaf(node.Second!, targetPaneId);
        if (first is null) return second;
        if (second is null) return first;
        return PaneNode.Split(node.SplitId!, node.Axis, node.Ratio, first, second);
    }

    private static PaneNode TransformSplit(PaneNode node, string splitId, Func<PaneNode, PaneNode> transform)
    {
        if (node.IsLeaf)
        {
            return node.DeepClone();
        }

        PaneNode mapped = PaneNode.Split(
            node.SplitId!,
            node.Axis,
            node.Ratio,
            TransformSplit(node.First!, splitId, transform),
            TransformSplit(node.Second!, splitId, transform));

        return mapped.SplitId == splitId ? transform(mapped) : mapped;
    }

    private static string NextPaneId(PaneNode root)
    {
        int max = 0;
        foreach (PaneNode leaf in CollectLeaves(root))
        {
            if (leaf.PaneId is not null &&
                leaf.PaneId.StartsWith("pane-", StringComparison.Ordinal) &&
                int.TryParse(leaf.PaneId.AsSpan(5), NumberStyles.None, CultureInfo.InvariantCulture, out int n) &&
                n > max)
            {
                max = n;
            }
        }
        return $"pane-{max + 1}";
    }

    private static string NextSplitId(PaneNode root)
    {
        int max = 0;
        ScanSplitIds(root, ref max);
        return $"split-{max + 1}";
    }

    private static void ScanSplitIds(PaneNode node, ref int max)
    {
        if (node.IsLeaf) return;
        if (node.SplitId is not null &&
            node.SplitId.StartsWith("split-", StringComparison.Ordinal) &&
            int.TryParse(node.SplitId.AsSpan(6), NumberStyles.None, CultureInfo.InvariantCulture, out int n) &&
            n > max)
        {
            max = n;
        }
        if (node.First is not null) ScanSplitIds(node.First, ref max);
        if (node.Second is not null) ScanSplitIds(node.Second, ref max);
    }
}
