using System.Collections;
using System.Collections.Specialized;
using System.ComponentModel;
using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using Tessel.App.ViewModels;
using Tessel.Core;

namespace Tessel.App.Controls;

/// <summary>
/// Geometry and resolved Obsidian visual state for a single rendered Silicon Die heatmap cell.
/// Exposed for hit-testing and deterministic test inspection.
/// </summary>
public readonly record struct CoreHeatmapCellLayout(
    Rect Bounds,
    CoreTileViewModel Tile,
    HeatmapCellVisual Visual,
    string Label,
    string LoadText,
    string TooltipText);

/// <summary>
/// Direct <see cref="DrawingContext"/> Silicon Die Luminous Intensity Heatmap control.
/// Replaces nested <c>ItemsControl</c> + <c>UniformGrid</c> + <c>Viewbox</c> visual trees with
/// lightweight frozen-brush/pen rendering, preserving 100% Obsidian Telemetry visual parity and tooltips.
/// </summary>
public sealed class CoreHeatmapCanvas : FrameworkElement
{
    private static readonly FontFamily MonoFamily = new("Cascadia Mono, Consolas, Courier New");
    private static readonly Typeface LabelTypeface = new(MonoFamily, FontStyles.Normal, FontWeights.Normal, FontStretches.Normal);
    private static readonly Typeface LoadTypeface = new(MonoFamily, FontStyles.Normal, FontWeights.SemiBold, FontStretches.Normal);

    private static readonly Dictionary<uint, Pen> BorderPenCache = new();
    private static readonly Dictionary<(uint Key, byte OpacityByte), Pen> GlowPenCache = new();

    public static readonly DependencyProperty CoresProperty = DependencyProperty.Register(
        nameof(Cores),
        typeof(IEnumerable),
        typeof(CoreHeatmapCanvas),
        new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender, OnCoresChanged));

    private readonly List<CoreTileViewModel> _subscribedTiles = new();
    private readonly List<CoreHeatmapCellLayout> _renderedCells = new();
    private INotifyCollectionChanged? _subscribedCollection;
    private int _hoveredIndex = -1;

    static CoreHeatmapCanvas()
    {
        SnapsToDevicePixelsProperty.OverrideMetadata(typeof(CoreHeatmapCanvas), new FrameworkPropertyMetadata(true));
        ClipToBoundsProperty.OverrideMetadata(typeof(CoreHeatmapCanvas), new FrameworkPropertyMetadata(true));
    }

    public CoreHeatmapCanvas()
    {
        Unloaded += OnUnloaded;
        Loaded += OnLoaded;
    }

    public IEnumerable? Cores
    {
        get => (IEnumerable?)GetValue(CoresProperty);
        set => SetValue(CoresProperty, value);
    }

    /// <summary>
    /// Snapshot of cells rendered during the most recent layout/render pass.
    /// </summary>
    public IReadOnlyList<CoreHeatmapCellLayout> RenderedCells => _renderedCells;

    /// <summary>
    /// Computed Silicon Die column count from the latest layout pass.
    /// </summary>
    public int ComputedColumns { get; private set; } = 1;

    /// <summary>
    /// Computed Silicon Die row count from the latest layout pass.
    /// </summary>
    public int ComputedRows { get; private set; } = 1;

    /// <summary>
    /// Returns the rendered heatmap cell covering <paramref name="point"/>, or <see langword="null"/> if outside.
    /// </summary>
    public CoreHeatmapCellLayout? HitTestCell(Point point)
    {
        for (int i = 0; i < _renderedCells.Count; i++)
        {
            if (_renderedCells[i].Bounds.Contains(point))
            {
                return _renderedCells[i];
            }
        }
        return null;
    }

    /// <summary>
    /// Synchronizes the cell layout snapshot immediately (used by render and headless STA layout verification).
    /// </summary>
    public void RebuildLayout(double width, double height)
    {
        _renderedCells.Clear();
        if (width <= 1.0 || height <= 1.0 || _subscribedTiles.Count == 0)
        {
            SiliconDieGridDimensions emptyDims = SiliconDieHeatmapMapper.ComputeGrid(_subscribedTiles.Count, width, height);
            ComputedColumns = emptyDims.Columns;
            ComputedRows = emptyDims.Rows;
            return;
        }

        int count = _subscribedTiles.Count;
        SiliconDieGridDimensions dims = SiliconDieHeatmapMapper.ComputeGrid(count, width, height);
        ComputedColumns = dims.Columns;
        ComputedRows = dims.Rows;

        double cellSlotW = width / dims.Columns;
        double cellSlotH = height / dims.Rows;
        const double margin = 1.5;

        for (int i = 0; i < count; i++)
        {
            int col = i % dims.Columns;
            int row = i / dims.Columns;
            double x = (col * cellSlotW) + margin;
            double y = (row * cellSlotH) + margin;
            double w = Math.Max(1.0, cellSlotW - (margin * 2.0));
            double h = Math.Max(1.0, cellSlotH - (margin * 2.0));

            CoreTileViewModel tile = _subscribedTiles[i];
            _renderedCells.Add(new CoreHeatmapCellLayout(
                Bounds: new Rect(x, y, w, h),
                Tile: tile,
                Visual: tile.HeatmapVisual,
                Label: tile.Label,
                LoadText: tile.LoadText,
                TooltipText: tile.TooltipText));
        }
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        RebuildLayout(finalSize.Width, finalSize.Height);
        return base.ArrangeOverride(finalSize);
    }

    protected override void OnRender(DrawingContext dc)
    {
        base.OnRender(dc);

        double width = ActualWidth;
        double height = ActualHeight;
        if (width <= 1.0 || height <= 1.0)
        {
            return;
        }

        // Transparent hit-test backdrop so hover tooltips trigger across the entire matrix
        dc.DrawRectangle(Brushes.Transparent, null, new Rect(0, 0, width, height));

        RebuildLayout(width, height);
        if (_renderedCells.Count == 0)
        {
            return;
        }

        double dpi = VisualTreeHelper.GetDpi(this).PixelsPerDip;
        if (dpi <= 0.0 || !double.IsFinite(dpi))
        {
            dpi = 1.0;
        }

        for (int i = 0; i < _renderedCells.Count; i++)
        {
            CoreHeatmapCellLayout cell = _renderedCells[i];
            Rect rect = cell.Bounds;
            HeatmapCellVisual vis = cell.Visual;

            SolidColorBrush fillBrush = ObsidianBrushes.ForRgb(vis.FillColor);
            Pen borderPen = GetOrCreateBorderPen(vis.BorderColor);
            dc.DrawRoundedRectangle(fillBrush, borderPen, rect, 3.0, 3.0);

            // Inner luminous peak glow stroke matching the XAML Border GlowOpacity
            if (vis.GlowOpacity > 0.02 && rect.Width > 6.0 && rect.Height > 6.0)
            {
                Pen glowPen = GetOrCreateGlowPen(vis.BorderColor, vis.GlowOpacity);
                var innerRect = new Rect(rect.X + 1.0, rect.Y + 1.0, rect.Width - 2.0, rect.Height - 2.0);
                dc.DrawRoundedRectangle(null, glowPen, innerRect, 2.0, 2.0);
            }

            // Centered tabular core label + load percentage scaled smoothly to fit cell bounds
            double availW = Math.Max(1.0, rect.Width - 6.0);
            double availH = Math.Max(1.0, rect.Height - 4.0);
            if (availW < 8.0 || availH < 8.0)
            {
                continue;
            }

            SolidColorBrush textBrush = ObsidianBrushes.ForRgb(vis.TextColor);
            var labelFt = new FormattedText(
                cell.Label,
                CultureInfo.InvariantCulture,
                FlowDirection.LeftToRight,
                LabelTypeface,
                9.5,
                textBrush,
                dpi);
            var loadFt = new FormattedText(
                cell.LoadText,
                CultureInfo.InvariantCulture,
                FlowDirection.LeftToRight,
                LoadTypeface,
                12.0,
                textBrush,
                dpi);

            double naturalW = Math.Max(labelFt.Width, loadFt.Width);
            double naturalH = labelFt.Height + loadFt.Height;
            double scale = 1.0;
            if (naturalW > availW) scale = Math.Min(scale, availW / naturalW);
            if (naturalH > availH) scale = Math.Min(scale, availH / naturalH);
            scale = Math.Clamp(scale, 0.35, 1.0);

            double drawnH = naturalH * scale;
            double startY = rect.Y + ((rect.Height - drawnH) * 0.5);

            if (scale < 0.999)
            {
                double cx = rect.X + (rect.Width * 0.5);
                dc.PushTransform(new ScaleTransform(scale, scale, cx, startY));
                dc.PushOpacity(0.88);
                dc.DrawText(labelFt, new Point(cx - (labelFt.Width * 0.5), startY));
                dc.Pop();
                dc.DrawText(loadFt, new Point(cx - (loadFt.Width * 0.5), startY + labelFt.Height));
                dc.Pop();
            }
            else
            {
                double cx = rect.X + (rect.Width * 0.5);
                dc.PushOpacity(0.88);
                dc.DrawText(labelFt, new Point(cx - (labelFt.Width * 0.5), startY));
                dc.Pop();
                dc.DrawText(loadFt, new Point(cx - (loadFt.Width * 0.5), startY + labelFt.Height));
            }
        }
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        Point pos = e.GetPosition(this);
        int found = -1;
        for (int i = 0; i < _renderedCells.Count; i++)
        {
            if (_renderedCells[i].Bounds.Contains(pos))
            {
                found = i;
                break;
            }
        }

        if (found != _hoveredIndex)
        {
            _hoveredIndex = found;
            ToolTip = found >= 0 ? _renderedCells[found].TooltipText : null;
        }
        else if (found >= 0 && !Equals(ToolTip, _renderedCells[found].TooltipText))
        {
            ToolTip = _renderedCells[found].TooltipText;
        }
    }

    protected override void OnMouseLeave(MouseEventArgs e)
    {
        base.OnMouseLeave(e);
        _hoveredIndex = -1;
        ToolTip = null;
    }

    private static void OnCoresChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is CoreHeatmapCanvas canvas)
        {
            canvas.Resubscribe(e.NewValue as IEnumerable);
            canvas.InvalidateVisual();
        }
    }

    private void OnLoaded(object sender, RoutedEventArgs e)
    {
        Resubscribe(Cores);
        InvalidateVisual();
    }

    private void OnUnloaded(object sender, RoutedEventArgs e)
    {
        DetachAll();
    }

    private void Resubscribe(IEnumerable? source)
    {
        DetachAll();
        if (source is INotifyCollectionChanged notify)
        {
            _subscribedCollection = notify;
            _subscribedCollection.CollectionChanged += OnCollectionChanged;
        }

        SyncTileSubscriptions(source);
    }

    private void DetachAll()
    {
        if (_subscribedCollection is not null)
        {
            _subscribedCollection.CollectionChanged -= OnCollectionChanged;
            _subscribedCollection = null;
        }

        for (int i = 0; i < _subscribedTiles.Count; i++)
        {
            _subscribedTiles[i].PropertyChanged -= OnTilePropertyChanged;
        }
        _subscribedTiles.Clear();
    }

    private void SyncTileSubscriptions(IEnumerable? source)
    {
        for (int i = 0; i < _subscribedTiles.Count; i++)
        {
            _subscribedTiles[i].PropertyChanged -= OnTilePropertyChanged;
        }
        _subscribedTiles.Clear();

        if (source is not null)
        {
            foreach (object? item in source)
            {
                if (item is CoreTileViewModel tile)
                {
                    tile.PropertyChanged += OnTilePropertyChanged;
                    _subscribedTiles.Add(tile);
                }
            }
        }
    }

    private void OnCollectionChanged(object? sender, NotifyCollectionChangedEventArgs e)
    {
        SyncTileSubscriptions(Cores);
        InvalidateVisual();
    }

    private void OnTilePropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        // Repaint on visual/load updates without rebuilding any WPF visual elements
        if (e.PropertyName is nameof(CoreTileViewModel.HeatmapVisual) or nameof(CoreTileViewModel.LoadText) or nameof(CoreTileViewModel.Label))
        {
            InvalidateVisual();
        }
    }

    private static Pen GetOrCreateBorderPen(RgbColor color)
    {
        uint key = ((uint)(color.R & 0xFE) << 16) | ((uint)(color.G & 0xFE) << 8) | (uint)(color.B & 0xFE);
        if (BorderPenCache.TryGetValue(key, out Pen? cached))
        {
            return cached;
        }

        if (BorderPenCache.Count >= 512)
        {
            BorderPenCache.Clear();
        }

        var pen = new Pen(ObsidianBrushes.ForRgb(color), 1.0);
        pen.Freeze();
        BorderPenCache[key] = pen;
        return pen;
    }

    private static Pen GetOrCreateGlowPen(RgbColor color, double opacity)
    {
        byte alpha = (byte)Math.Clamp(Math.Round(opacity * 255.0), 0, 255);
        byte qAlpha = (byte)(alpha & 0xF8);
        uint key = ((uint)(color.R & 0xFE) << 16) | ((uint)(color.G & 0xFE) << 8) | (uint)(color.B & 0xFE);
        var cacheKey = (key, qAlpha);

        if (GlowPenCache.TryGetValue(cacheKey, out Pen? cached))
        {
            return cached;
        }

        if (GlowPenCache.Count >= 512)
        {
            GlowPenCache.Clear();
        }

        var brush = new SolidColorBrush(Color.FromArgb(alpha, color.R, color.G, color.B));
        brush.Freeze();
        var pen = new Pen(brush, 1.5);
        pen.Freeze();
        GlowPenCache[cacheKey] = pen;
        return pen;
    }
}
