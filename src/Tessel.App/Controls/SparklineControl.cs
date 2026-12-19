using System.Windows;
using System.Windows.Media;
using Tessel.App.ViewModels;

namespace Tessel.App.Controls;

/// <summary>
/// Lightweight hardware telemetry sparkline rendered directly with <see cref="StreamGeometry"/>
/// and frozen pens/brushes. Preserves horizontal time alignment across <see langword="null"/> gaps.
/// </summary>
public sealed class SparklineControl : FrameworkElement
{
    public static readonly DependencyProperty ValuesProperty = DependencyProperty.Register(
        nameof(Values),
        typeof(IReadOnlyList<double?>),
        typeof(SparklineControl),
        new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty StrokeBrushProperty = DependencyProperty.Register(
        nameof(StrokeBrush),
        typeof(Brush),
        typeof(SparklineControl),
        new FrameworkPropertyMetadata(ObsidianBrushes.Nominal, FrameworkPropertyMetadataOptions.AffectsRender, OnPenInvalidated));

    public static readonly DependencyProperty FillBrushProperty = DependencyProperty.Register(
        nameof(FillBrush),
        typeof(Brush),
        typeof(SparklineControl),
        new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty StrokeThicknessProperty = DependencyProperty.Register(
        nameof(StrokeThickness),
        typeof(double),
        typeof(SparklineControl),
        new FrameworkPropertyMetadata(1.5, FrameworkPropertyMetadataOptions.AffectsRender, OnPenInvalidated));

    public static readonly DependencyProperty MinimumProperty = DependencyProperty.Register(
        nameof(Minimum),
        typeof(double),
        typeof(SparklineControl),
        new FrameworkPropertyMetadata(0.0, FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty MaximumProperty = DependencyProperty.Register(
        nameof(Maximum),
        typeof(double),
        typeof(SparklineControl),
        new FrameworkPropertyMetadata(100.0, FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty AutoScaleProperty = DependencyProperty.Register(
        nameof(AutoScale),
        typeof(bool),
        typeof(SparklineControl),
        new FrameworkPropertyMetadata(false, FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty AutoScaleFloorProperty = DependencyProperty.Register(
        nameof(AutoScaleFloor),
        typeof(double),
        typeof(SparklineControl),
        new FrameworkPropertyMetadata(1.0, FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty ShowAreaFillProperty = DependencyProperty.Register(
        nameof(ShowAreaFill),
        typeof(bool),
        typeof(SparklineControl),
        new FrameworkPropertyMetadata(true, FrameworkPropertyMetadataOptions.AffectsRender));

    private Pen? _cachedPen;
    private Brush? _cachedPenBrush;
    private double _cachedPenThickness;

    static SparklineControl()
    {
        SnapsToDevicePixelsProperty.OverrideMetadata(typeof(SparklineControl), new FrameworkPropertyMetadata(false));
        IsHitTestVisibleProperty.OverrideMetadata(typeof(SparklineControl), new FrameworkPropertyMetadata(false));
    }

    public IReadOnlyList<double?>? Values
    {
        get => (IReadOnlyList<double?>?)GetValue(ValuesProperty);
        set => SetValue(ValuesProperty, value);
    }

    public Brush StrokeBrush
    {
        get => (Brush)GetValue(StrokeBrushProperty);
        set => SetValue(StrokeBrushProperty, value);
    }

    public Brush? FillBrush
    {
        get => (Brush?)GetValue(FillBrushProperty);
        set => SetValue(FillBrushProperty, value);
    }

    public double StrokeThickness
    {
        get => (double)GetValue(StrokeThicknessProperty);
        set => SetValue(StrokeThicknessProperty, value);
    }

    public double Minimum
    {
        get => (double)GetValue(MinimumProperty);
        set => SetValue(MinimumProperty, value);
    }

    public double Maximum
    {
        get => (double)GetValue(MaximumProperty);
        set => SetValue(MaximumProperty, value);
    }

    public bool AutoScale
    {
        get => (bool)GetValue(AutoScaleProperty);
        set => SetValue(AutoScaleProperty, value);
    }

    public double AutoScaleFloor
    {
        get => (double)GetValue(AutoScaleFloorProperty);
        set => SetValue(AutoScaleFloorProperty, value);
    }

    public bool ShowAreaFill
    {
        get => (bool)GetValue(ShowAreaFillProperty);
        set => SetValue(ShowAreaFillProperty, value);
    }

    protected override void OnRender(DrawingContext drawingContext)
    {
        base.OnRender(drawingContext);

        double width = ActualWidth;
        double height = ActualHeight;
        if (width <= 1.0 || height <= 1.0)
        {
            return;
        }

        IReadOnlyList<double?>? series = Values;
        if (series is null || series.Count == 0)
        {
            return;
        }

        double min = Minimum;
        double max = Maximum;
        if (AutoScale)
        {
            double observedMax = AutoScaleFloor > 0 ? AutoScaleFloor : 1.0;
            for (int i = 0; i < series.Count; i++)
            {
                if (series[i] is double v && double.IsFinite(v) && v > observedMax)
                {
                    observedMax = v;
                }
            }

            min = 0.0;
            max = observedMax * 1.1;
        }

        double range = max - min;
        if (!double.IsFinite(range) || range <= 0.0)
        {
            range = 100.0;
        }

        double thickness = Math.Max(0.5, StrokeThickness);
        double topPad = thickness * 0.5;
        double bottomPad = thickness * 0.5;
        double plotHeight = Math.Max(1.0, height - topPad - bottomPad);
        double bottomY = topPad + plotHeight;

        int count = series.Count;
        double stepX = count > 1 ? width / (count - 1) : 0.0;

        var strokeGeometry = new StreamGeometry();
        var fillGeometry = ShowAreaFill ? new StreamGeometry() : null;

        Pen pen = GetOrCreateFrozenPen(StrokeBrush ?? ObsidianBrushes.Nominal, thickness);
        Brush? fillBrush = ShowAreaFill ? ResolveFillBrush() : null;

        bool hasSingleIsolatedPoints = false;

        using (StreamGeometryContext strokeCtx = strokeGeometry.Open())
        using (StreamGeometryContext? fillCtx = fillGeometry?.Open())
        {
            int segmentStartIdx = -1;
            Point segmentStartPt = default;
            Point segmentEndPt = default;

            for (int i = 0; i < count; i++)
            {
                double? raw = series[i];
                bool isValid = raw is double v && double.IsFinite(v);

                if (isValid)
                {
                    double x = count == 1 ? width : i * stepX;
                    double norm = Math.Clamp((raw!.Value - min) / range, 0.0, 1.0);
                    double y = bottomY - (norm * plotHeight);
                    var pt = new Point(x, y);

                    if (segmentStartIdx < 0)
                    {
                        segmentStartIdx = i;
                        segmentStartPt = pt;
                        segmentEndPt = pt;
                        strokeCtx.BeginFigure(pt, isFilled: false, isClosed: false);
                    }
                    else
                    {
                        strokeCtx.LineTo(pt, isStroked: true, isSmoothJoin: true);
                        segmentEndPt = pt;
                    }
                }
                else if (segmentStartIdx >= 0)
                {
                    FlushSegmentFill(fillCtx, series, segmentStartIdx, i - 1, count, stepX, width, min, range, bottomY, plotHeight, segmentStartPt, segmentEndPt);
                    if (segmentStartIdx == i - 1)
                    {
                        hasSingleIsolatedPoints = true;
                    }

                    segmentStartIdx = -1;
                }
            }

            if (segmentStartIdx >= 0)
            {
                FlushSegmentFill(fillCtx, series, segmentStartIdx, count - 1, count, stepX, width, min, range, bottomY, plotHeight, segmentStartPt, segmentEndPt);
                if (segmentStartIdx == count - 1)
                {
                    hasSingleIsolatedPoints = true;
                }
            }
        }

        strokeGeometry.Freeze();
        fillGeometry?.Freeze();

        if (fillGeometry is not null && fillBrush is not null)
        {
            drawingContext.DrawGeometry(fillBrush, null, fillGeometry);
        }

        drawingContext.DrawGeometry(null, pen, strokeGeometry);

        if (hasSingleIsolatedPoints)
        {
            // Draw crisp dots for isolated single-point segments
            for (int i = 0; i < count; i++)
            {
                if (series[i] is double v && double.IsFinite(v))
                {
                    bool prevValid = i > 0 && series[i - 1] is double pv && double.IsFinite(pv);
                    bool nextValid = i < count - 1 && series[i + 1] is double nv && double.IsFinite(nv);
                    if (!prevValid && !nextValid)
                    {
                        double x = count == 1 ? width - thickness : i * stepX;
                        double norm = Math.Clamp((v - min) / range, 0.0, 1.0);
                        double y = bottomY - (norm * plotHeight);
                        drawingContext.DrawEllipse(pen.Brush, null, new Point(x, y), thickness, thickness);
                    }
                }
            }
        }
    }

    private static void FlushSegmentFill(
        StreamGeometryContext? fillCtx,
        IReadOnlyList<double?> series,
        int startIdx,
        int endIdx,
        int totalCount,
        double stepX,
        double width,
        double min,
        double range,
        double bottomY,
        double plotHeight,
        Point startPt,
        Point endPt)
    {
        if (fillCtx is null || endIdx <= startIdx)
        {
            return;
        }

        fillCtx.BeginFigure(new Point(startPt.X, bottomY), isFilled: true, isClosed: true);
        fillCtx.LineTo(startPt, isStroked: false, isSmoothJoin: false);

        for (int i = startIdx + 1; i <= endIdx; i++)
        {
            double x = totalCount == 1 ? width : i * stepX;
            double norm = Math.Clamp((series[i]!.Value - min) / range, 0.0, 1.0);
            double y = bottomY - (norm * plotHeight);
            fillCtx.LineTo(new Point(x, y), isStroked: false, isSmoothJoin: false);
        }

        fillCtx.LineTo(new Point(endPt.X, bottomY), isStroked: false, isSmoothJoin: false);
    }

    private Brush? ResolveFillBrush()
    {
        if (FillBrush is not null)
        {
            return FillBrush;
        }

        if (StrokeBrush is SolidColorBrush solid)
        {
            Color c = solid.Color;
            var derived = new SolidColorBrush(Color.FromArgb(0x24, c.R, c.G, c.B));
            derived.Freeze();
            return derived;
        }

        return ObsidianBrushes.NominalFill;
    }

    private Pen GetOrCreateFrozenPen(Brush brush, double thickness)
    {
        if (_cachedPen is not null &&
            ReferenceEquals(_cachedPenBrush, brush) &&
            Math.Abs(_cachedPenThickness - thickness) < 0.001)
        {
            return _cachedPen;
        }

        Brush frozenBrush = brush.IsFrozen ? brush : brush.Clone();
        if (!frozenBrush.IsFrozen)
        {
            frozenBrush.Freeze();
        }

        var pen = new Pen(frozenBrush, thickness)
        {
            StartLineCap = PenLineCap.Round,
            EndLineCap = PenLineCap.Round,
            LineJoin = PenLineJoin.Round
        };
        pen.Freeze();

        _cachedPen = pen;
        _cachedPenBrush = brush;
        _cachedPenThickness = thickness;
        return pen;
    }

    private static void OnPenInvalidated(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is SparklineControl control)
        {
            control._cachedPen = null;
        }
    }
}
