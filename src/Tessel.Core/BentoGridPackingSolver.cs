namespace Tessel.Core;

/// <summary>
/// High-level layout strategy selected by the aspect-ratio-aware grid packing solver.
/// </summary>
public enum PackingDisposition
{
    LeftAnchored,
    TopAnchored,
    HorizontalRibbon,
    MiniStrip
}

/// <summary>
/// Exact rectangle and adaptive density tier assigned to a single dashboard tile.
/// </summary>
public readonly record struct TilePlacement(
    DashboardTileId TileId,
    double X,
    double Y,
    double Width,
    double Height,
    TileDensityTier DensityTier);

/// <summary>
/// Complete zero-scroll, gap-free viewport packing plan for all active dashboard tiles.
/// </summary>
public readonly record struct BentoPackingPlan(
    PackingDisposition Disposition,
    double ViewportWidth,
    double ViewportHeight,
    IReadOnlyList<TilePlacement> Placements);

/// <summary>
/// Pure, deterministic, aspect-ratio-aware grid packing solver filling 100% of the viewport with zero orphan holes.
/// </summary>
public static class BentoGridPackingSolver
{
    /// <summary>
    /// Computes an exact non-overlapping, gap-free tile partition for the given viewport dimensions and NPU visibility.
    /// </summary>
    public static BentoPackingPlan Solve(double viewportWidth, double viewportHeight, bool includeNpu) =>
        Solve(viewportWidth, viewportHeight, includeNpu, allowMiniStrip: true);

    /// <summary>
    /// Computes an exact non-overlapping, gap-free tile partition for the given viewport dimensions,
    /// NPU visibility, and whether narrow widths may enter <see cref="PackingDisposition.MiniStrip"/>.
    /// </summary>
    public static BentoPackingPlan Solve(double viewportWidth, double viewportHeight, bool includeNpu, bool allowMiniStrip)
    {
        // Sanitize non-finite or non-positive dimensions to a safe minimum 1x1 box
        double w = double.IsFinite(viewportWidth) ? Math.Max(1.0, viewportWidth) : 1.0;
        double h = double.IsFinite(viewportHeight) ? Math.Max(1.0, viewportHeight) : 1.0;

        var placements = new List<TilePlacement>(includeNpu ? 7 : 6);
        PackingDisposition disposition;

        // Select layout disposition from width, height, and aspect ratio
        if (allowMiniStrip && w < LayoutModeResolver.MiniStripMaxWidth)
        {
            disposition = PackingDisposition.MiniStrip;
            PackMiniStrip(placements, w, h, includeNpu);
        }
        else if (h < 340.0)
        {
            disposition = PackingDisposition.HorizontalRibbon;
            PackHorizontalRibbon(placements, w, h, includeNpu);
        }
        else if ((w >= 1080.0 && (w / h) >= 1.25) || (w >= 760.0 && (w / h) >= 1.45))
        {
            disposition = PackingDisposition.LeftAnchored;
            PackLeftAnchored(placements, w, h, includeNpu);
        }
        else
        {
            disposition = PackingDisposition.TopAnchored;
            PackTopAnchored(placements, w, h, includeNpu);
        }

        return new BentoPackingPlan(disposition, w, h, placements);
    }

    private static void PackMiniStrip(List<TilePlacement> placements, double w, double h, bool includeNpu)
    {
        // Vertical single-column stack filling 100% of viewportHeight
        if (includeNpu)
        {
            PartitionColumn(placements, 0.0, 0.0, w, h,
            [
                (DashboardTileId.Cpu, 1.45),
                (DashboardTileId.Gpu, 1.0),
                (DashboardTileId.Memory, 1.0),
                (DashboardTileId.ThermalsPower, 1.0),
                (DashboardTileId.Storage, 1.0),
                (DashboardTileId.Network, 1.0),
                (DashboardTileId.Npu, 0.95)
            ]);
        }
        else
        {
            PartitionColumn(placements, 0.0, 0.0, w, h,
            [
                (DashboardTileId.Cpu, 1.45),
                (DashboardTileId.Gpu, 1.0),
                (DashboardTileId.Memory, 1.0),
                (DashboardTileId.ThermalsPower, 1.0),
                (DashboardTileId.Storage, 1.0),
                (DashboardTileId.Network, 1.0)
            ]);
        }
    }

    private static void PackHorizontalRibbon(List<TilePlacement> placements, double w, double h, bool includeNpu)
    {
        // Single-row horizontal ribbon for short-wide viewports
        if (includeNpu)
        {
            PartitionRow(placements, 0.0, 0.0, w, h,
            [
                (DashboardTileId.Cpu, 0.25),
                (DashboardTileId.Gpu, 0.13),
                (DashboardTileId.Memory, 0.13),
                (DashboardTileId.ThermalsPower, 0.15),
                (DashboardTileId.Storage, 0.115),
                (DashboardTileId.Network, 0.115),
                (DashboardTileId.Npu, 0.11)
            ]);
        }
        else
        {
            PartitionRow(placements, 0.0, 0.0, w, h,
            [
                (DashboardTileId.Cpu, 0.28),
                (DashboardTileId.Gpu, 0.15),
                (DashboardTileId.Memory, 0.15),
                (DashboardTileId.ThermalsPower, 0.16),
                (DashboardTileId.Storage, 0.13),
                (DashboardTileId.Network, 0.13)
            ]);
        }
    }

    private static void PackLeftAnchored(List<TilePlacement> placements, double w, double h, bool includeNpu)
    {
        // Anchor CPU full-height on the left; pack remaining tiles in two exact rows on the right
        double cpuWidth = w * (includeNpu ? 0.39 : 0.41);
        double rightWidth = w - cpuWidth;
        placements.Add(CreatePlacement(DashboardTileId.Cpu, 0.0, 0.0, cpuWidth, h));

        double row1Height = h * 0.50;
        double row2Height = h - row1Height;

        if (includeNpu)
        {
            PartitionRow(placements, cpuWidth, 0.0, rightWidth, row1Height,
            [
                (DashboardTileId.Gpu, 0.39),
                (DashboardTileId.Memory, 0.39),
                (DashboardTileId.Npu, 0.22)
            ]);
        }
        else
        {
            PartitionRow(placements, cpuWidth, 0.0, rightWidth, row1Height,
            [
                (DashboardTileId.Gpu, 0.50),
                (DashboardTileId.Memory, 0.50)
            ]);
        }

        PartitionRow(placements, cpuWidth, row1Height, rightWidth, row2Height,
        [
            (DashboardTileId.ThermalsPower, 0.36),
            (DashboardTileId.Storage, 0.32),
            (DashboardTileId.Network, 0.32)
        ]);
    }

    private static void PackTopAnchored(List<TilePlacement> placements, double w, double h, bool includeNpu)
    {
        // Anchor CPU full-width at the top; pack remaining tiles cleanly into the remaining height
        double cpuHeight = h * (w < 600.0 ? 0.34 : 0.40);
        double remY = cpuHeight;
        double remHeight = h - cpuHeight;
        placements.Add(CreatePlacement(DashboardTileId.Cpu, 0.0, 0.0, w, cpuHeight));

        if (w >= 600.0)
        {
            // Wide-enough square/tall viewports use two balanced horizontal sub-rows
            double row1Height = remHeight * 0.50;
            double row2Height = remHeight - row1Height;

            if (includeNpu)
            {
                PartitionRow(placements, 0.0, remY, w, row1Height,
                [
                    (DashboardTileId.Gpu, 0.39),
                    (DashboardTileId.Memory, 0.39),
                    (DashboardTileId.Npu, 0.22)
                ]);
            }
            else
            {
                PartitionRow(placements, 0.0, remY, w, row1Height,
                [
                    (DashboardTileId.Gpu, 0.50),
                    (DashboardTileId.Memory, 0.50)
                ]);
            }

            PartitionRow(placements, 0.0, remY + row1Height, w, row2Height,
            [
                (DashboardTileId.ThermalsPower, 0.36),
                (DashboardTileId.Storage, 0.32),
                (DashboardTileId.Network, 0.32)
            ]);
            return;
        }

        // Narrower 380..599.9 viewports avoid 3-column squeeze by stacking 2 balanced columns
        if (includeNpu)
        {
            double row1Height = remHeight * 0.34;
            double row2Height = remHeight * 0.34;
            double row3Height = remHeight - row1Height - row2Height;

            PartitionRow(placements, 0.0, remY, w, row1Height,
            [
                (DashboardTileId.Gpu, 0.50),
                (DashboardTileId.Memory, 0.50)
            ]);

            PartitionRow(placements, 0.0, remY + row1Height, w, row2Height,
            [
                (DashboardTileId.ThermalsPower, 0.54),
                (DashboardTileId.Storage, 0.46)
            ]);

            PartitionRow(placements, 0.0, remY + row1Height + row2Height, w, row3Height,
            [
                (DashboardTileId.Network, 0.56),
                (DashboardTileId.Npu, 0.44)
            ]);
        }
        else
        {
            double leftWidth = w * 0.50;
            double rightWidth = w - leftWidth;

            PartitionColumn(placements, 0.0, remY, leftWidth, remHeight,
            [
                (DashboardTileId.Gpu, 0.50),
                (DashboardTileId.ThermalsPower, 0.50)
            ]);

            PartitionColumn(placements, leftWidth, remY, rightWidth, remHeight,
            [
                (DashboardTileId.Memory, 0.36),
                (DashboardTileId.Storage, 0.32),
                (DashboardTileId.Network, 0.32)
            ]);
        }
    }

    private static void PartitionRow(
        List<TilePlacement> placements,
        double startX,
        double y,
        double totalWidth,
        double height,
        ReadOnlySpan<(DashboardTileId TileId, double Weight)> items)
    {
        double totalWeight = 0.0;
        for (int i = 0; i < items.Length; i++)
        {
            totalWeight += items[i].Weight;
        }

        double cursorX = startX;
        double endX = startX + totalWidth;

        // Subtract remaining width on the final tile to prevent floating-point drift
        for (int i = 0; i < items.Length; i++)
        {
            double tileWidth = i == items.Length - 1
                ? endX - cursorX
                : totalWidth * (items[i].Weight / totalWeight);

            placements.Add(CreatePlacement(items[i].TileId, cursorX, y, tileWidth, height));
            cursorX += tileWidth;
        }
    }

    private static void PartitionColumn(
        List<TilePlacement> placements,
        double x,
        double startY,
        double width,
        double totalHeight,
        ReadOnlySpan<(DashboardTileId TileId, double Weight)> items)
    {
        double totalWeight = 0.0;
        for (int i = 0; i < items.Length; i++)
        {
            totalWeight += items[i].Weight;
        }

        double cursorY = startY;
        double endY = startY + totalHeight;

        // Subtract remaining height on the final tile to prevent floating-point drift
        for (int i = 0; i < items.Length; i++)
        {
            double tileHeight = i == items.Length - 1
                ? endY - cursorY
                : totalHeight * (items[i].Weight / totalWeight);

            placements.Add(CreatePlacement(items[i].TileId, x, cursorY, width, tileHeight));
            cursorY += tileHeight;
        }
    }

    private static TilePlacement CreatePlacement(DashboardTileId tileId, double x, double y, double width, double height)
    {
        TileDensityTier densityTier = TileDensityResolver.Resolve(tileId, width, height);
        return new TilePlacement(tileId, x, y, width, height, densityTier);
    }
}
