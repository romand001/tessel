using Avalonia;
using Avalonia.Controls;
using Tessel.Core;

namespace Tessel.Linux.App.Controls;

/// <summary>
/// Custom synchronous Avalonia layout panel that delegates viewport partitioning to
/// <see cref="BentoGridPackingSolver"/> during Measure/Arrange for 1:1 cursor resize tracking
/// with zero scrollbars, zero orphan holes, and per-tile adaptive density tiers.
/// </summary>
public sealed class BentoPackingPanel : Panel
{
    public static readonly AttachedProperty<DashboardTileId> TileIdProperty =
        AvaloniaProperty.RegisterAttached<BentoPackingPanel, Control, DashboardTileId>("TileId", DashboardTileId.Cpu);

    public static readonly StyledProperty<bool> IncludeNpuProperty =
        AvaloniaProperty.Register<BentoPackingPanel, bool>(nameof(IncludeNpu), defaultValue: false);

    public static readonly StyledProperty<bool> AllowMiniStripProperty =
        AvaloniaProperty.Register<BentoPackingPanel, bool>(nameof(AllowMiniStrip), defaultValue: true);

    public static readonly StyledProperty<IReadOnlyCollection<DashboardTileId>?> VisibleTilesProperty =
        AvaloniaProperty.Register<BentoPackingPanel, IReadOnlyCollection<DashboardTileId>?>(nameof(VisibleTiles), defaultValue: null);

    public static readonly AttachedProperty<TileDensityTier> DensityTierProperty =
        AvaloniaProperty.RegisterAttached<BentoPackingPanel, Control, TileDensityTier>(
            "DensityTier",
            defaultValue: TileDensityTier.Full,
            inherits: true);

    public static readonly AttachedProperty<PackingDisposition> DispositionProperty =
        AvaloniaProperty.RegisterAttached<BentoPackingPanel, Control, PackingDisposition>(
            "Disposition",
            defaultValue: PackingDisposition.LeftAnchored,
            inherits: true);

    static BentoPackingPanel()
    {
        AffectsParentMeasure<BentoPackingPanel>(TileIdProperty);
        AffectsMeasure<BentoPackingPanel>(IncludeNpuProperty, AllowMiniStripProperty, VisibleTilesProperty);
        AffectsArrange<BentoPackingPanel>(IncludeNpuProperty, AllowMiniStripProperty, VisibleTilesProperty);
    }

    public bool IncludeNpu
    {
        get => GetValue(IncludeNpuProperty);
        set => SetValue(IncludeNpuProperty, value);
    }

    public bool AllowMiniStrip
    {
        get => GetValue(AllowMiniStripProperty);
        set => SetValue(AllowMiniStripProperty, value);
    }

    public IReadOnlyCollection<DashboardTileId>? VisibleTiles
    {
        get => GetValue(VisibleTilesProperty);
        set => SetValue(VisibleTilesProperty, value);
    }

    public static DashboardTileId GetTileId(Control element) => element.GetValue(TileIdProperty);
    public static void SetTileId(Control element, DashboardTileId value) => element.SetValue(TileIdProperty, value);

    public static TileDensityTier GetDensityTier(Control element) => element.GetValue(DensityTierProperty);
    public static void SetDensityTier(Control element, TileDensityTier value) => element.SetValue(DensityTierProperty, value);

    public static PackingDisposition GetDisposition(Control element) => element.GetValue(DispositionProperty);
    public static void SetDisposition(Control element, PackingDisposition value) => element.SetValue(DispositionProperty, value);

    protected override Size MeasureOverride(Size availableSize)
    {
        (double w, double h) = ResolveMeasureBounds(availableSize);
        if (w <= 0.0 || h <= 0.0)
        {
            BentoPackingPlan collapsedPlan = BentoGridPackingSolver.Solve(1.0, 1.0, IncludeNpu, AllowMiniStrip);
            SetDispositionIfChanged(this, collapsedPlan.Disposition);
            foreach (Control child in Children)
            {
                DashboardTileId tileId = GetTileId(child);
                if (tileId == DashboardTileId.Npu && !IncludeNpu)
                {
                    SetVisibleIfChanged(child, false);
                    continue;
                }

                SetVisibleIfChanged(child, true);
                SetDispositionIfChanged(child, collapsedPlan.Disposition);
                SetDensityTierIfChanged(child, TileDensityTier.Micro);
                child.Measure(new Size(0.0, 0.0));
            }

            return new Size(w, h);
        }

        BentoPackingPlan plan = SolvePlan(w, h);
        SetDispositionIfChanged(this, plan.Disposition);
        var lookup = BuildPlacementLookup(plan.Placements);

        foreach (Control child in Children)
        {
            DashboardTileId tileId = GetTileId(child);
            if (!lookup.TryGetValue(tileId, out TilePlacement placement))
            {
                SetVisibleIfChanged(child, false);
                continue;
            }

            // Update visibility, disposition, and density tier solely during Measure (with equality guards)
            // so ArrangeOverride never invalidates Measure and triggers a layout cycle.
            SetVisibleIfChanged(child, true);
            SetDispositionIfChanged(child, plan.Disposition);
            SetDensityTierIfChanged(child, placement.DensityTier);
            Rect snapped = SnapPlacement(placement);
            child.Measure(snapped.Size);
        }

        return new Size(w, h);
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        (double w, double h) = ResolveArrangeBounds(finalSize);
        if (w <= 0.0 || h <= 0.0)
        {
            foreach (Control child in Children)
            {
                child.Arrange(default);
            }

            return new Size(w, h);
        }

        BentoPackingPlan plan = SolvePlan(w, h);
        var lookup = BuildPlacementLookup(plan.Placements);

        foreach (Control child in Children)
        {
            DashboardTileId tileId = GetTileId(child);
            if (!lookup.TryGetValue(tileId, out TilePlacement placement))
            {
                child.Arrange(default);
                continue;
            }

            child.Arrange(SnapPlacement(placement));
        }

        return new Size(w, h);
    }

    private static void SetVisibleIfChanged(Control child, bool visible)
    {
        if (child.IsVisible != visible)
        {
            child.IsVisible = visible;
        }
    }

    private static void SetDispositionIfChanged(Control element, PackingDisposition disposition)
    {
        if (GetDisposition(element) != disposition)
        {
            SetDisposition(element, disposition);
        }
    }

    private static void SetDensityTierIfChanged(Control element, TileDensityTier tier)
    {
        if (GetDensityTier(element) != tier)
        {
            SetDensityTier(element, tier);
        }
    }

    private static Rect SnapPlacement(TilePlacement placement)
    {
        double x0 = Math.Round(placement.X);
        double y0 = Math.Round(placement.Y);
        double x1 = Math.Round(placement.X + placement.Width);
        double y1 = Math.Round(placement.Y + placement.Height);
        return new Rect(x0, y0, Math.Max(0.0, x1 - x0), Math.Max(0.0, y1 - y0));
    }

    private BentoPackingPlan SolvePlan(double w, double h)
    {
        IReadOnlyCollection<DashboardTileId>? visible = VisibleTiles;
        return visible is { Count: > 0 }
            ? BentoGridPackingSolver.SolveVisible(w, h, visible, AllowMiniStrip)
            : BentoGridPackingSolver.Solve(w, h, IncludeNpu, AllowMiniStrip);
    }

    private (double Width, double Height) ResolveMeasureBounds(Size availableSize)
    {
        double w = double.IsFinite(availableSize.Width)
            ? Math.Max(0.0, availableSize.Width)
            : (double.IsFinite(Bounds.Width) && Bounds.Width > 0.0 ? Bounds.Width : 1080.0);

        double h = double.IsFinite(availableSize.Height)
            ? Math.Max(0.0, availableSize.Height)
            : (double.IsFinite(Bounds.Height) && Bounds.Height > 0.0 ? Bounds.Height : 720.0);

        return (w, h);
    }

    private static (double Width, double Height) ResolveArrangeBounds(Size finalSize)
    {
        double w = double.IsFinite(finalSize.Width) ? Math.Max(0.0, finalSize.Width) : 1080.0;
        double h = double.IsFinite(finalSize.Height) ? Math.Max(0.0, finalSize.Height) : 720.0;
        return (w, h);
    }

    private static Dictionary<DashboardTileId, TilePlacement> BuildPlacementLookup(IReadOnlyList<TilePlacement> placements)
    {
        var lookup = new Dictionary<DashboardTileId, TilePlacement>(placements.Count);
        for (int i = 0; i < placements.Count; i++)
        {
            lookup[placements[i].TileId] = placements[i];
        }

        return lookup;
    }
}
