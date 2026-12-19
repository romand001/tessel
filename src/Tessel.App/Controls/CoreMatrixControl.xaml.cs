using System.Collections;
using System.Collections.Specialized;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using Tessel.Core;

namespace Tessel.App.Controls;

/// <summary>
/// Silicon Die Luminous Intensity Heatmap matrix rendering per-core/thread cells with continuous
/// luminance encoding, hover telemetry tooltips, and Physical/Logical toggle, or a compact bar spectrum in Mini Strip mode.
/// </summary>
public partial class CoreMatrixControl : UserControl
{
    public static readonly DependencyProperty CoresProperty = DependencyProperty.Register(
        nameof(Cores),
        typeof(IEnumerable),
        typeof(CoreMatrixControl),
        new PropertyMetadata(null, OnCoresChanged));

    public static readonly DependencyProperty ColumnsProperty = DependencyProperty.Register(
        nameof(Columns),
        typeof(int),
        typeof(CoreMatrixControl),
        new PropertyMetadata(4));

    public static readonly DependencyProperty ComputedColumnsProperty = DependencyProperty.Register(
        nameof(ComputedColumns),
        typeof(int),
        typeof(CoreMatrixControl),
        new PropertyMetadata(4));

    public static readonly DependencyProperty ComputedRowsProperty = DependencyProperty.Register(
        nameof(ComputedRows),
        typeof(int),
        typeof(CoreMatrixControl),
        new PropertyMetadata(1));

    public static readonly DependencyProperty IsSpectrumModeProperty = DependencyProperty.Register(
        nameof(IsSpectrumMode),
        typeof(bool),
        typeof(CoreMatrixControl),
        new PropertyMetadata(false));

    public static readonly DependencyProperty CoreDisplayModeProperty = DependencyProperty.Register(
        nameof(CoreDisplayMode),
        typeof(CoreDisplayMode),
        typeof(CoreMatrixControl),
        new PropertyMetadata(CoreDisplayMode.Physical));

    public static readonly DependencyProperty SetDisplayModeCommandProperty = DependencyProperty.Register(
        nameof(SetDisplayModeCommand),
        typeof(ICommand),
        typeof(CoreMatrixControl),
        new PropertyMetadata(null));

    public static readonly DependencyProperty SummaryTextProperty = DependencyProperty.Register(
        nameof(SummaryText),
        typeof(string),
        typeof(CoreMatrixControl),
        new PropertyMetadata("SILICON DIE"));

    private INotifyCollectionChanged? _subscribedCollection;

    public CoreMatrixControl()
    {
        InitializeComponent();
        Loaded += OnLoaded;
        Unloaded += OnUnloaded;
        SizeChanged += OnControlSizeChanged;
    }

    public IEnumerable? Cores
    {
        get => (IEnumerable?)GetValue(CoresProperty);
        set => SetValue(CoresProperty, value);
    }

    public int Columns
    {
        get => (int)GetValue(ColumnsProperty);
        set => SetValue(ColumnsProperty, value);
    }

    public int ComputedColumns
    {
        get => (int)GetValue(ComputedColumnsProperty);
        private set => SetValue(ComputedColumnsProperty, value);
    }

    public int ComputedRows
    {
        get => (int)GetValue(ComputedRowsProperty);
        private set => SetValue(ComputedRowsProperty, value);
    }

    public bool IsSpectrumMode
    {
        get => (bool)GetValue(IsSpectrumModeProperty);
        set => SetValue(IsSpectrumModeProperty, value);
    }

    public CoreDisplayMode CoreDisplayMode
    {
        get => (CoreDisplayMode)GetValue(CoreDisplayModeProperty);
        set => SetValue(CoreDisplayModeProperty, value);
    }

    public ICommand? SetDisplayModeCommand
    {
        get => (ICommand?)GetValue(SetDisplayModeCommandProperty);
        set => SetValue(SetDisplayModeCommandProperty, value);
    }

    public string SummaryText
    {
        get => (string)GetValue(SummaryTextProperty);
        set => SetValue(SummaryTextProperty, value);
    }

    protected override Size MeasureOverride(Size constraint)
    {
        // Recompute Silicon Die dimensions against incoming constraint so UniformGrid measures with exact rows/columns
        double gridW = double.IsFinite(constraint.Width) && constraint.Width > 0.0
            ? constraint.Width
            : (double.IsFinite(ActualWidth) && ActualWidth > 0.0 ? ActualWidth : 0.0);

        double gridH = double.IsFinite(constraint.Height) && constraint.Height > 28.0
            ? constraint.Height - 28.0
            : (double.IsFinite(ActualHeight) && ActualHeight > 28.0 ? ActualHeight - 28.0 : 0.0);

        UpdateGridDimensions(gridW, gridH);
        return base.MeasureOverride(constraint);
    }

    private static void OnCoresChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is CoreMatrixControl control)
        {
            control.ResubscribeCollection(e.NewValue as IEnumerable);
            control.UpdateGridDimensionsFromActualBounds();
        }
    }

    private void OnLoaded(object sender, RoutedEventArgs e)
    {
        ResubscribeCollection(Cores);
        UpdateGridDimensionsFromActualBounds();
    }

    private void OnUnloaded(object sender, RoutedEventArgs e)
    {
        DetachCollection();
    }

    private void OnControlSizeChanged(object sender, SizeChangedEventArgs e)
    {
        UpdateGridDimensionsFromActualBounds();
    }

    private void OnMatrixItemsSizeChanged(object sender, SizeChangedEventArgs e)
    {
        UpdateGridDimensions(e.NewSize.Width, e.NewSize.Height);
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
        double gridW = MatrixItemsControl is not null && MatrixItemsControl.ActualWidth > 0.0
            ? MatrixItemsControl.ActualWidth
            : (ActualWidth > 0.0 ? ActualWidth : 0.0);

        double gridH = MatrixItemsControl is not null && MatrixItemsControl.ActualHeight > 0.0
            ? MatrixItemsControl.ActualHeight
            : (ActualHeight > 28.0 ? ActualHeight - 28.0 : 0.0);

        UpdateGridDimensions(gridW, gridH);
    }

    private void UpdateGridDimensions(double availableWidth, double availableHeight)
    {
        int count = CountCores(Cores);
        SiliconDieGridDimensions dims = SiliconDieHeatmapMapper.ComputeGrid(count, availableWidth, availableHeight);
        if (ComputedColumns != dims.Columns)
        {
            ComputedColumns = dims.Columns;
        }

        if (ComputedRows != dims.Rows)
        {
            ComputedRows = dims.Rows;
        }
    }

    private static int CountCores(IEnumerable? cores)
    {
        if (cores is null)
        {
            return 0;
        }

        if (cores is ICollection collection)
        {
            return collection.Count;
        }

        int count = 0;
        foreach (object? _ in cores)
        {
            count++;
        }

        return count;
    }
}
