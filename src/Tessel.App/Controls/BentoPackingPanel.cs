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

    private double _lastSolvedWidth = -1.0;
    private double _lastSolvedHeight = -1.0;
    private bool _lastSolvedIncludeNpu;
    private bool _lastSolvedAllowMiniStrip;
    private IReadOnlyCollection<DashboardTileId>? _lastSolvedVisibleTiles;
    private BentoPackingPlan _lastSolvedPlan;
    private bool _hasLastSolvedPlan;

    protected override Size MeasureOverride(Size availableSize)
    {
        (double w, double h) = ResolveMeasureBounds(availableSize);
        if (w <= 0.0 || h <= 0.0)
        {
            // Collapse cleanly when constrained to zero width or height rather than expanding to fallback bounds
            BentoPackingPlan collapsedPlan = BentoGridPackingSolver.Solve(1.0, 1.0, IncludeNpu, AllowMiniStrip);
            SetDispositionIfChanged(this, collapsedPlan.Disposition);
            foreach (UIElement child in InternalChildren)
            {
                DashboardTileId tileId = GetTileId(child);
                if (tileId == DashboardTileId.Npu && !IncludeNpu)
                {
                    if (child.Visibility != Visibility.Collapsed) child.Visibility = Visibility.Collapsed;
                    continue;
                }

                if (child.Visibility != Visibility.Visible) child.Visibility = Visibility.Visible;
                SetDispositionIfChanged(child, collapsedPlan.Disposition);
                SetDensityTierIfChanged(child, TileDensityTier.Micro);
                child.Measure(new Size(0.0, 0.0));
            }

            return new Size(w, h);
        }

        BentoPackingPlan plan = SolvePlanCached(w, h);
        SetDispositionIfChanged(this, plan.Disposition);

        // Index resolved placements by tile ID for O(1) child lookup
        var lookup = BuildPlacementLookup(plan.Placements);

        foreach (UIElement child in InternalChildren)
        {
            DashboardTileId tileId = GetTileId(child);
            if (!lookup.TryGetValue(tileId, out TilePlacement placement))
            {
                if (child.Visibility != Visibility.Collapsed) child.Visibility = Visibility.Collapsed;
                continue;
            }

            // Propagate disposition and density tier only when changed to avoid inherited DP invalidation storms
            if (child.Visibility != Visibility.Visible) child.Visibility = Visibility.Visible;
            SetDispositionIfChanged(child, plan.Disposition);
            SetDensityTierIfChanged(child, placement.DensityTier);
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
            SetDispositionIfChanged(this, collapsedPlan.Disposition);
            foreach (UIElement child in InternalChildren)
            {
                DashboardTileId tileId = GetTileId(child);
                if (tileId == DashboardTileId.Npu && !IncludeNpu)
                {
                    if (child.Visibility != Visibility.Collapsed) child.Visibility = Visibility.Collapsed;
                    child.Arrange(Rect.Empty);
                    continue;
                }

                if (child.Visibility != Visibility.Visible) child.Visibility = Visibility.Visible;
                SetDispositionIfChanged(child, collapsedPlan.Disposition);
                SetDensityTierIfChanged(child, TileDensityTier.Micro);
                child.Arrange(new Rect(0.0, 0.0, 0.0, 0.0));
            }

            return new Size(w, h);
        }

        BentoPackingPlan plan = SolvePlanCached(w, h);
        SetDispositionIfChanged(this, plan.Disposition);

        var lookup = BuildPlacementLookup(plan.Placements);

        foreach (UIElement child in InternalChildren)
        {
            DashboardTileId tileId = GetTileId(child);
            if (!lookup.TryGetValue(tileId, out TilePlacement placement))
            {
                if (child.Visibility != Visibility.Collapsed) child.Visibility = Visibility.Collapsed;
                child.Arrange(Rect.Empty);
                continue;
            }

            if (child.Visibility != Visibility.Visible) child.Visibility = Visibility.Visible;
            SetDispositionIfChanged(child, plan.Disposition);
            SetDensityTierIfChanged(child, placement.DensityTier);
            child.Arrange(new Rect(placement.X, placement.Y, placement.Width, placement.Height));
        }

        return new Size(w, h);
    }

    private BentoPackingPlan SolvePlanCached(double w, double h)
    {
        IReadOnlyCollection<DashboardTileId>? visible = VisibleTiles;
        if (_hasLastSolvedPlan &&
            Math.Abs(_lastSolvedWidth - w) < 0.01 &&
            Math.Abs(_lastSolvedHeight - h) < 0.01 &&
            _lastSolvedIncludeNpu == IncludeNpu &&
            _lastSolvedAllowMiniStrip == AllowMiniStrip &&
            ReferenceEquals(_lastSolvedVisibleTiles, visible))
        {
            return _lastSolvedPlan;
        }

        BentoPackingPlan solved = visible is { Count: > 0 }
            ? BentoGridPackingSolver.SolveVisible(w, h, visible, AllowMiniStrip)
            : BentoGridPackingSolver.Solve(w, h, IncludeNpu, AllowMiniStrip);

        _lastSolvedWidth = w;
        _lastSolvedHeight = h;
        _lastSolvedIncludeNpu = IncludeNpu;
        _lastSolvedAllowMiniStrip = AllowMiniStrip;
        _lastSolvedVisibleTiles = visible;
        _lastSolvedPlan = solved;
        _hasLastSolvedPlan = true;
        return solved;
    }

    private static void SetDispositionIfChanged(DependencyObject element, PackingDisposition value)
    {
        if (GetDisposition(element) != value)
        {
            SetDisposition(element, value);
        }
    }

    private static void SetDensityTierIfChanged(DependencyObject element, TileDensityTier value)
    {
        if (GetDensityTier(element) != value)
        {
            SetDensityTier(element, value);
        }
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
