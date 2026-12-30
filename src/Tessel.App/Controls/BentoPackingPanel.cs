using System.Windows;
using System.Windows.Controls;
using Tessel.Core;

namespace Tessel.App.Controls;

/// <summary>
/// Custom synchronous WPF layout panel that delegates viewport partitioning to
/// <see cref="BentoGridPackingSolver"/> during Measure/Arrange for 1:1 cursor resize tracking
/// with zero scrollbars, zero orphan holes, and per-tile adaptive density tiers.
/// </summary>
public sealed class BentoPackingPanel : Panel
{
    public static readonly DependencyProperty TileIdProperty = DependencyProperty.RegisterAttached(
        "TileId",
        typeof(DashboardTileId),
        typeof(BentoPackingPanel),
        new FrameworkPropertyMetadata(DashboardTileId.Cpu, FrameworkPropertyMetadataOptions.AffectsParentMeasure));

    public static readonly DependencyProperty IncludeNpuProperty = DependencyProperty.Register(
        nameof(IncludeNpu),
        typeof(bool),
        typeof(BentoPackingPanel),
        new FrameworkPropertyMetadata(false, FrameworkPropertyMetadataOptions.AffectsMeasure | FrameworkPropertyMetadataOptions.AffectsArrange));

    public static readonly DependencyProperty AllowMiniStripProperty = DependencyProperty.Register(
        nameof(AllowMiniStrip),
        typeof(bool),
        typeof(BentoPackingPanel),
        new FrameworkPropertyMetadata(true, FrameworkPropertyMetadataOptions.AffectsMeasure | FrameworkPropertyMetadataOptions.AffectsArrange));

    public static readonly DependencyProperty VisibleTilesProperty = DependencyProperty.Register(
        nameof(VisibleTiles),
        typeof(IReadOnlyCollection<DashboardTileId>),
        typeof(BentoPackingPanel),
        new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsMeasure | FrameworkPropertyMetadataOptions.AffectsArrange));

    public static readonly DependencyProperty DensityTierProperty = DependencyProperty.RegisterAttached(
        "DensityTier",
        typeof(TileDensityTier),
        typeof(BentoPackingPanel),
        new FrameworkPropertyMetadata(TileDensityTier.Full, FrameworkPropertyMetadataOptions.Inherits));

    public static readonly DependencyProperty DispositionProperty = DependencyProperty.RegisterAttached(
        "Disposition",
        typeof(PackingDisposition),
        typeof(BentoPackingPanel),
        new FrameworkPropertyMetadata(PackingDisposition.LeftAnchored, FrameworkPropertyMetadataOptions.Inherits));

    /// <summary>
    /// Gets or sets whether the dynamic NPU tile is included in the active layout partition.
    /// </summary>
    public bool IncludeNpu
    {
        get => (bool)GetValue(IncludeNpuProperty);
        set => SetValue(IncludeNpuProperty, value);
    }

    /// <summary>
    /// Gets or sets whether widths below 380px may switch to <see cref="PackingDisposition.MiniStrip"/>.
    /// </summary>
    public bool AllowMiniStrip
    {
        get => (bool)GetValue(AllowMiniStripProperty);
        set => SetValue(AllowMiniStripProperty, value);
    }

    /// <summary>
    /// Optional explicit subset of visible tiles; when <see langword="null"/>, packs all 6 or 7 tiles per <see cref="IncludeNpu"/>.
    /// </summary>
    public IReadOnlyCollection<DashboardTileId>? VisibleTiles
    {
        get => (IReadOnlyCollection<DashboardTileId>?)GetValue(VisibleTilesProperty);
        set => SetValue(VisibleTilesProperty, value);
    }

    /// <summary>
    /// Gets the dashboard tile identifier assigned to <paramref name="element"/>.
    /// </summary>
    public static DashboardTileId GetTileId(DependencyObject element)
    {
        return (DashboardTileId)element.GetValue(TileIdProperty);
    }

    /// <summary>
    /// Sets the dashboard tile identifier on <paramref name="element"/>.
    /// </summary>
    public static void SetTileId(DependencyObject element, DashboardTileId value)
    {
        element.SetValue(TileIdProperty, value);
    }

    /// <summary>
    /// Gets the resolved inside-tile density tier for <paramref name="element"/>.
    /// </summary>
    public static TileDensityTier GetDensityTier(DependencyObject element)
    {
        return (TileDensityTier)element.GetValue(DensityTierProperty);
    }

    /// <summary>
    /// Sets the resolved inside-tile density tier on <paramref name="element"/>.
    /// </summary>
    public static void SetDensityTier(DependencyObject element, TileDensityTier value)
    {
        element.SetValue(DensityTierProperty, value);
    }

    /// <summary>
    /// Gets the active packing disposition on <paramref name="element"/>.
    /// </summary>
    public static PackingDisposition GetDisposition(DependencyObject element)
    {
        return (PackingDisposition)element.GetValue(DispositionProperty);
    }

    /// <summary>
    /// Sets the active packing disposition on <paramref name="element"/>.
    /// </summary>
    public static void SetDisposition(DependencyObject element, PackingDisposition value)
    {
        element.SetValue(DispositionProperty, value);
    }

    protected override Size MeasureOverride(Size availableSize)
    {
        (double w, double h) = ResolveMeasureBounds(availableSize);
        if (w <= 0.0 || h <= 0.0)
        {
            // Collapse cleanly when constrained to zero width or height rather than expanding to fallback bounds
            BentoPackingPlan collapsedPlan = BentoGridPackingSolver.Solve(1.0, 1.0, IncludeNpu, AllowMiniStrip);
            SetDisposition(this, collapsedPlan.Disposition);
            foreach (UIElement child in InternalChildren)
            {
                DashboardTileId tileId = GetTileId(child);
                if (tileId == DashboardTileId.Npu && !IncludeNpu)
                {
                    child.Visibility = Visibility.Collapsed;
                    continue;
                }

                child.Visibility = Visibility.Visible;
                SetDisposition(child, collapsedPlan.Disposition);
                SetDensityTier(child, TileDensityTier.Micro);
                child.Measure(new Size(0.0, 0.0));
            }

            return new Size(w, h);
        }

        BentoPackingPlan plan = SolvePlan(w, h);
        SetDisposition(this, plan.Disposition);

        // Index resolved placements by tile ID for O(1) child lookup
        var lookup = BuildPlacementLookup(plan.Placements);

        foreach (UIElement child in InternalChildren)
        {
            DashboardTileId tileId = GetTileId(child);
            if (!lookup.TryGetValue(tileId, out TilePlacement placement))
            {
                child.Visibility = Visibility.Collapsed;
                continue;
            }

            // Propagate disposition and density tier before measuring so adaptive elements size accurately
            child.Visibility = Visibility.Visible;
            SetDisposition(child, plan.Disposition);
            SetDensityTier(child, placement.DensityTier);
            child.Measure(new Size(placement.Width, placement.Height));
        }

        return new Size(w, h);
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        (double w, double h) = ResolveArrangeBounds(finalSize);
        if (w <= 0.0 || h <= 0.0)
        {
            BentoPackingPlan collapsedPlan = BentoGridPackingSolver.Solve(1.0, 1.0, IncludeNpu, AllowMiniStrip);
            SetDisposition(this, collapsedPlan.Disposition);
            foreach (UIElement child in InternalChildren)
            {
                DashboardTileId tileId = GetTileId(child);
                if (tileId == DashboardTileId.Npu && !IncludeNpu)
                {
                    child.Visibility = Visibility.Collapsed;
                    child.Arrange(Rect.Empty);
                    continue;
                }

                child.Visibility = Visibility.Visible;
                SetDisposition(child, collapsedPlan.Disposition);
                SetDensityTier(child, TileDensityTier.Micro);
                child.Arrange(new Rect(0.0, 0.0, 0.0, 0.0));
            }

            return new Size(w, h);
        }

        BentoPackingPlan plan = SolvePlan(w, h);
        SetDisposition(this, plan.Disposition);

        var lookup = BuildPlacementLookup(plan.Placements);

        foreach (UIElement child in InternalChildren)
        {
            DashboardTileId tileId = GetTileId(child);
            if (!lookup.TryGetValue(tileId, out TilePlacement placement))
            {
                child.Visibility = Visibility.Collapsed;
                child.Arrange(Rect.Empty);
                continue;
            }

            child.Visibility = Visibility.Visible;
            SetDisposition(child, plan.Disposition);
            SetDensityTier(child, placement.DensityTier);
            child.Arrange(new Rect(placement.X, placement.Y, placement.Width, placement.Height));
        }

        return new Size(w, h);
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
        // Only fall back when incoming measure constraint is non-finite (e.g. PositiveInfinity or NaN)
        double w = double.IsFinite(availableSize.Width)
            ? Math.Max(0.0, availableSize.Width)
            : (double.IsFinite(ActualWidth) && ActualWidth > 0.0 ? ActualWidth : 1080.0);

        double h = double.IsFinite(availableSize.Height)
            ? Math.Max(0.0, availableSize.Height)
            : (double.IsFinite(ActualHeight) && ActualHeight > 0.0 ? ActualHeight : 720.0);

        return (w, h);
    }

    private (double Width, double Height) ResolveArrangeBounds(Size finalSize)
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
