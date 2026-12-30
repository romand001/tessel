using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Media.Immutable;
using Tessel.Linux.App.Converters;

namespace Tessel.Linux.App.Controls;

/// <summary>
/// Lightweight hardware telemetry sparkline rendered directly with Skia-backed <see cref="StreamGeometry"/>
/// and cached pens/brushes. Preserves horizontal time alignment across <see langword="null"/> gaps.
/// </summary>
public sealed class SparklineControl : Control
{
    public static readonly StyledProperty<IReadOnlyList<double?>?> ValuesProperty =
        AvaloniaProperty.Register<SparklineControl, IReadOnlyList<double?>?>(nameof(Values));

    public static readonly StyledProperty<IBrush?> StrokeBrushProperty =
        AvaloniaProperty.Register<SparklineControl, IBrush?>(nameof(StrokeBrush), defaultValue: AvaloniaObsidianBrushes.Nominal);

    public static readonly StyledProperty<IBrush?> FillBrushProperty =
        AvaloniaProperty.Register<SparklineControl, IBrush?>(nameof(FillBrush));

    public static readonly StyledProperty<double> StrokeThicknessProperty =
        AvaloniaProperty.Register<SparklineControl, double>(nameof(StrokeThickness), defaultValue: 1.5);

    public static readonly StyledProperty<double> MinimumProperty =
        AvaloniaProperty.Register<SparklineControl, double>(nameof(Minimum), defaultValue: 0.0);

    public static readonly StyledProperty<double> MaximumProperty =
        AvaloniaProperty.Register<SparklineControl, double>(nameof(Maximum), defaultValue: 100.0);

    public static readonly StyledProperty<bool> AutoScaleProperty =
        AvaloniaProperty.Register<SparklineControl, bool>(nameof(AutoScale), defaultValue: false);

    public static readonly StyledProperty<double> AutoScaleFloorProperty =
        AvaloniaProperty.Register<SparklineControl, double>(nameof(AutoScaleFloor), defaultValue: 1.0);

    public static readonly StyledProperty<bool> ShowAreaFillProperty =
        AvaloniaProperty.Register<SparklineControl, bool>(nameof(ShowAreaFill), defaultValue: true);

    private IPen? _cachedPen;
    private IBrush? _cachedPenBrush;
    private double _cachedPenThickness;

    static SparklineControl()
    {
        IsHitTestVisibleProperty.OverrideDefaultValue<SparklineControl>(false);
        AffectsRender<SparklineControl>(
            ValuesProperty,
            StrokeBrushProperty,
            FillBrushProperty,
            StrokeThicknessProperty,
            MinimumProperty,
            MaximumProperty,
            AutoScaleProperty,
            AutoScaleFloorProperty,
            ShowAreaFillProperty);
    }

    public IReadOnlyList<double?>? Values
    {
        get => GetValue(ValuesProperty);
        set => SetValue(ValuesProperty, value);
    }

    public IBrush? StrokeBrush
    {
        get => GetValue(StrokeBrushProperty);
        set => SetValue(StrokeBrushProperty, value);
    }

    public IBrush? FillBrush
    {
        get => GetValue(FillBrushProperty);
        set => SetValue(FillBrushProperty, value);
    }

    public double StrokeThickness
    {
        get => GetValue(StrokeThicknessProperty);
        set => SetValue(StrokeThicknessProperty, value);
    }

    public double Minimum
    {
        get => GetValue(MinimumProperty);
        set => SetValue(MinimumProperty, value);
    }

    public double Maximum
    {
        get => GetValue(MaximumProperty);
        set => SetValue(MaximumProperty, value);
    }

    public bool AutoScale
    {
        get => GetValue(AutoScaleProperty);
        set => SetValue(AutoScaleProperty, value);
    }

    public double AutoScaleFloor
    {
        get => GetValue(AutoScaleFloorProperty);
        set => SetValue(AutoScaleFloorProperty, value);
    }

    public bool ShowAreaFill
    {
        get => GetValue(ShowAreaFillProperty);
        set => SetValue(ShowAreaFillProperty, value);
    }

    public override void Render(DrawingContext context)
    {
        base.Render(context);

        double width = Bounds.Width;
        double height = Bounds.Height;
        if (width <= 1.0 || height <= 1.0) return;

        IReadOnlyList<double?>? series = Values;
        if (series is null || series.Count == 0) return;

        double min = Minimum;
        double max = Maximum;
        if (AutoScale)
        {
            double observedMax = AutoScaleFloor > 0.0 ? AutoScaleFloor : 1.0;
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

        IBrush activeStroke = StrokeBrush ?? AvaloniaObsidianBrushes.Nominal;
        IPen pen = GetOrCreatePen(activeStroke, thickness);
        IBrush? fillBrush = ShowAreaFill ? ResolveFillBrush(activeStroke) : null;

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
                        strokeCtx.BeginFigure(pt, isFilled: false);
                    }
                    else
                    {
                        strokeCtx.LineTo(pt);
                        segmentEndPt = pt;
                    }
                }
                else if (segmentStartIdx >= 0)
                {
                    strokeCtx.EndFigure(isClosed: false);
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
                strokeCtx.EndFigure(isClosed: false);
                FlushSegmentFill(fillCtx, series, segmentStartIdx, count - 1, count, stepX, width, min, range, bottomY, plotHeight, segmentStartPt, segmentEndPt);
                if (segmentStartIdx == count - 1)
                {
                    hasSingleIsolatedPoints = true;
                }
            }
        }

        if (fillGeometry is not null && fillBrush is not null)
        {
            context.DrawGeometry(fillBrush, null, fillGeometry);
        }

        context.DrawGeometry(null, pen, strokeGeometry);

        if (hasSingleIsolatedPoints)
        {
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
                        context.DrawEllipse(activeStroke, null, new Point(x, y), thickness, thickness);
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
        if (fillCtx is null || endIdx <= startIdx) return;

        fillCtx.BeginFigure(new Point(startPt.X, bottomY), isFilled: true);
        fillCtx.LineTo(startPt);

        for (int i = startIdx + 1; i <= endIdx; i++)
        {
            double x = totalCount == 1 ? width : i * stepX;
            double norm = Math.Clamp((series[i]!.Value - min) / range, 0.0, 1.0);
            double y = bottomY - (norm * plotHeight);
            fillCtx.LineTo(new Point(x, y));
        }

        fillCtx.LineTo(new Point(endPt.X, bottomY));
        fillCtx.EndFigure(isClosed: true);
    }

    private IBrush ResolveFillBrush(IBrush stroke)
    {
        if (FillBrush is not null) return FillBrush;
        if (stroke is ISolidColorBrush solid)
        {
            Color c = solid.Color;
            return new ImmutableSolidColorBrush(Color.FromArgb(0x24, c.R, c.G, c.B));
        }

        return AvaloniaObsidianBrushes.NominalFill;
    }

    private IPen GetOrCreatePen(IBrush brush, double thickness)
    {
        if (_cachedPen is not null &&
            ReferenceEquals(_cachedPenBrush, brush) &&
            Math.Abs(_cachedPenThickness - thickness) < 0.001)
        {
            return _cachedPen;
        }

        var pen = new Pen(brush, thickness, lineCap: PenLineCap.Round, lineJoin: PenLineJoin.Round);
        _cachedPen = pen;
        _cachedPenBrush = brush;
        _cachedPenThickness = thickness;
        return pen;
    }
}
