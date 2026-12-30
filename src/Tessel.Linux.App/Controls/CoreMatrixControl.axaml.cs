using System.Collections;
using System.Collections.Specialized;
using System.Windows.Input;
using Avalonia;
using Avalonia.Controls;
using Tessel.Core;

namespace Tessel.Linux.App.Controls;

/// <summary>
/// Silicon Die Luminous Intensity Heatmap matrix rendering per-core/thread cells with continuous
/// luminance encoding, hover telemetry tooltips, and Physical/Logical toggle, or a compact bar spectrum in Mini Strip mode.
/// </summary>
public partial class CoreMatrixControl : UserControl
{
    public static readonly StyledProperty<IEnumerable?> CoresProperty =
        AvaloniaProperty.Register<CoreMatrixControl, IEnumerable?>(nameof(Cores));

    public static readonly StyledProperty<int> ColumnsProperty =
        AvaloniaProperty.Register<CoreMatrixControl, int>(nameof(Columns), defaultValue: 4);

    public static readonly StyledProperty<int> ComputedColumnsProperty =
        AvaloniaProperty.Register<CoreMatrixControl, int>(nameof(ComputedColumns), defaultValue: 4);

    public static readonly StyledProperty<int> ComputedRowsProperty =
        AvaloniaProperty.Register<CoreMatrixControl, int>(nameof(ComputedRows), defaultValue: 1);

    public static readonly StyledProperty<bool> IsSpectrumModeProperty =
        AvaloniaProperty.Register<CoreMatrixControl, bool>(nameof(IsSpectrumMode), defaultValue: false);

    public static readonly StyledProperty<CoreDisplayMode> CoreDisplayModeProperty =
        AvaloniaProperty.Register<CoreMatrixControl, CoreDisplayMode>(nameof(CoreDisplayMode), defaultValue: CoreDisplayMode.Physical);

    public static readonly StyledProperty<ICommand?> SetDisplayModeCommandProperty =
        AvaloniaProperty.Register<CoreMatrixControl, ICommand?>(nameof(SetDisplayModeCommand));

    public static readonly StyledProperty<string> SummaryTextProperty =
        AvaloniaProperty.Register<CoreMatrixControl, string>(nameof(SummaryText), defaultValue: "SILICON DIE");

    private INotifyCollectionChanged? _subscribedCollection;

    static CoreMatrixControl()
    {
        CoresProperty.Changed.AddClassHandler<CoreMatrixControl>((ctrl, e) =>
        {
            ctrl.ResubscribeCollection(e.NewValue as IEnumerable);
            ctrl.UpdateGridDimensionsFromActualBounds();
        });
    }

    public CoreMatrixControl()
    {
        InitializeComponent();
        SizeChanged += (_, _) => UpdateGridDimensionsFromActualBounds();
        if (MatrixItemsControl is not null)
        {
            MatrixItemsControl.SizeChanged += (_, e) => UpdateGridDimensions(e.NewSize.Width, e.NewSize.Height);
        }
    }

    public IEnumerable? Cores
    {
        get => GetValue(CoresProperty);
        set => SetValue(CoresProperty, value);
    }

    public int Columns
    {
        get => GetValue(ColumnsProperty);
        set => SetValue(ColumnsProperty, value);
    }

    public int ComputedColumns
    {
        get => GetValue(ComputedColumnsProperty);
        private set => SetValue(ComputedColumnsProperty, value);
    }

    public int ComputedRows
    {
        get => GetValue(ComputedRowsProperty);
        private set => SetValue(ComputedRowsProperty, value);
    }

    public bool IsSpectrumMode
    {
        get => GetValue(IsSpectrumModeProperty);
        set => SetValue(IsSpectrumModeProperty, value);
    }

    public CoreDisplayMode CoreDisplayMode
    {
        get => GetValue(CoreDisplayModeProperty);
        set => SetValue(CoreDisplayModeProperty, value);
    }

    public ICommand? SetDisplayModeCommand
    {
        get => GetValue(SetDisplayModeCommandProperty);
        set => SetValue(SetDisplayModeCommandProperty, value);
    }

    public string SummaryText
    {
        get => GetValue(SummaryTextProperty);
        set => SetValue(SummaryTextProperty, value);
    }

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        ResubscribeCollection(Cores);
        UpdateGridDimensionsFromActualBounds();
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnDetachedFromVisualTree(e);
        DetachCollection();
    }

    protected override Size MeasureOverride(Size availableSize)
    {
        double gridW = double.IsFinite(availableSize.Width) && availableSize.Width > 0.0
            ? availableSize.Width
            : (double.IsFinite(Bounds.Width) && Bounds.Width > 0.0 ? Bounds.Width : 0.0);

        double gridH = double.IsFinite(availableSize.Height) && availableSize.Height > 28.0
            ? availableSize.Height - 28.0
            : (double.IsFinite(Bounds.Height) && Bounds.Height > 28.0 ? Bounds.Height - 28.0 : 0.0);

        UpdateGridDimensions(gridW, gridH);
        return base.MeasureOverride(availableSize);
    }

    private void ResubscribeCollection(IEnumerable? newCores)
    {
        DetachCollection();
        if (newCores is INotifyCollectionChanged notify)
        {
            _subscribedCollection = notify;
            _subscribedCollection.CollectionChanged += OnCoresCollectionChanged;
        }
    }

    private void DetachCollection()
    {
        if (_subscribedCollection is not null)
        {
            _subscribedCollection.CollectionChanged -= OnCoresCollectionChanged;
            _subscribedCollection = null;
        }
    }

    private void OnCoresCollectionChanged(object? sender, NotifyCollectionChangedEventArgs e)
    {
        UpdateGridDimensionsFromActualBounds();
    }

    private void UpdateGridDimensionsFromActualBounds()
    {
        double gridW = MatrixItemsControl is not null && MatrixItemsControl.Bounds.Width > 0.0
            ? MatrixItemsControl.Bounds.Width
            : (Bounds.Width > 0.0 ? Bounds.Width : 0.0);

        double gridH = MatrixItemsControl is not null && MatrixItemsControl.Bounds.Height > 0.0
            ? MatrixItemsControl.Bounds.Height
            : (Bounds.Height > 28.0 ? Bounds.Height - 28.0 : 0.0);

        UpdateGridDimensions(gridW, gridH);
    }

    private void UpdateGridDimensions(double availableWidth, double availableHeight)
    {
        int count = CountCores(Cores);
        SiliconDieGridDimensions dims = SiliconDieHeatmapMapper.ComputeGrid(count, availableWidth, availableHeight);
        if (ComputedColumns != dims.Columns) ComputedColumns = dims.Columns;
        if (ComputedRows != dims.Rows) ComputedRows = dims.Rows;
    }

    private static int CountCores(IEnumerable? cores)
    {
        if (cores is null) return 0;
        if (cores is ICollection collection) return collection.Count;

        int count = 0;
        foreach (object? _ in cores) count++;
        return count;
    }
}
