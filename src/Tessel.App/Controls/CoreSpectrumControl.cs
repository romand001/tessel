using System.Collections;
using System.Collections.Specialized;
using System.ComponentModel;
using System.Windows;
using System.Windows.Media;
using Tessel.App.ViewModels;
using Tessel.Core;

namespace Tessel.App.Controls;

/// <summary>
/// Compact vertical bar-spectrum control representing per-core/thread utilization
/// inside the &lt; 380px Mini Strip HUD.
/// </summary>
public sealed class CoreSpectrumControl : FrameworkElement
{
    public static readonly DependencyProperty CoresProperty = DependencyProperty.Register(
        nameof(Cores),
        typeof(IEnumerable),
        typeof(CoreSpectrumControl),
        new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender, OnCoresChanged));

    private static readonly SolidColorBrush TrackBrush = CreateFrozenBrush(Color.FromRgb(0x1C, 0x20, 0x29));

    private INotifyCollectionChanged? _subscribedCollection;
    private readonly List<INotifyPropertyChanged> _subscribedItems = new();

    public CoreSpectrumControl()
    {
        Loaded += OnLoaded;
        Unloaded += OnUnloaded;
    }

    public IEnumerable? Cores
    {
        get => (IEnumerable?)GetValue(CoresProperty);
        set => SetValue(CoresProperty, value);
    }

    protected override void OnRender(DrawingContext drawingContext)
    {
        base.OnRender(drawingContext);

        double width = ActualWidth;
        double height = ActualHeight;
        if (width <= 2.0 || height <= 2.0 || Cores is null)
        {
            return;
        }

        var items = new List<CoreTileViewModel>();
        foreach (object? item in Cores)
        {
            if (item is CoreTileViewModel tile)
            {
                items.Add(tile);
            }
        }

        if (items.Count == 0)
        {
            return;
        }

        double gap = items.Count > 16 ? 1.0 : 2.0;
        double totalGap = gap * Math.Max(0, items.Count - 1);
        double barWidth = Math.Max(1.5, (width - totalGap) / items.Count);

        for (int i = 0; i < items.Count; i++)
        {
            CoreTileViewModel core = items[i];
            double x = i * (barWidth + gap);
            if (x >= width)
            {
                break;
            }

            double clampedWidth = Math.Min(barWidth, width - x);
            drawingContext.DrawRectangle(TrackBrush, null, new Rect(x, 0, clampedWidth, height));

            double ratio = Math.Clamp(core.LoadPercent / 100.0, 0.0, 1.0);
            double fillHeight = Math.Max(ratio > 0.01 ? 1.5 : 0.0, ratio * height);
            if (fillHeight > 0.0)
            {
                HeatmapCellVisual visual = SiliconDieHeatmapMapper.Map(core.LoadPercent);
                SolidColorBrush fillBrush = ObsidianBrushes.ForRgb(visual.FillColor);
                SolidColorBrush borderBrush = ObsidianBrushes.ForRgb(visual.BorderColor);
                double topY = height - fillHeight;
                drawingContext.DrawRectangle(fillBrush, null, new Rect(x, topY, clampedWidth, fillHeight));

                // Draw a crisp luminous cap at the top of each active bar for Silicon Die continuity
                double capHeight = Math.Min(1.5, fillHeight);
                drawingContext.DrawRectangle(borderBrush, null, new Rect(x, topY, clampedWidth, capHeight));
            }
        }
    }

    private static void OnCoresChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is CoreSpectrumControl control)
        {
            control.Resubscribe(e.NewValue as IEnumerable);
            control.InvalidateVisual();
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

    private void Resubscribe(IEnumerable? newCores)
    {
        DetachAll();

        if (newCores is INotifyCollectionChanged notifyCollection)
        {
            _subscribedCollection = notifyCollection;
            _subscribedCollection.CollectionChanged += OnCollectionChanged;
        }

        AttachItemHandlers(newCores);
    }

    private void DetachAll()
    {
        if (_subscribedCollection is not null)
        {
            _subscribedCollection.CollectionChanged -= OnCollectionChanged;
            _subscribedCollection = null;
        }

        DetachItemHandlers();
    }

    private void AttachItemHandlers(IEnumerable? cores)
    {
        if (cores is null)
        {
            return;
        }

        foreach (object? item in cores)
        {
            if (item is INotifyPropertyChanged npc)
            {
                npc.PropertyChanged += OnItemPropertyChanged;
                _subscribedItems.Add(npc);
            }
        }
    }

    private void DetachItemHandlers()
    {
        for (int i = 0; i < _subscribedItems.Count; i++)
        {
            _subscribedItems[i].PropertyChanged -= OnItemPropertyChanged;
        }

        _subscribedItems.Clear();
    }

    private void OnCollectionChanged(object? sender, NotifyCollectionChangedEventArgs e)
    {
        DetachItemHandlers();
        AttachItemHandlers(Cores);
        InvalidateVisual();
    }

    private void OnItemPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is null
            or nameof(CoreTileViewModel.LoadPercent)
            or nameof(CoreTileViewModel.Severity)
            or nameof(CoreTileViewModel.HeatmapVisual))
        {
            InvalidateVisual();
        }
    }

    private static SolidColorBrush CreateFrozenBrush(Color color)
    {
        var brush = new SolidColorBrush(color);
        brush.Freeze();
        return brush;
    }
}
