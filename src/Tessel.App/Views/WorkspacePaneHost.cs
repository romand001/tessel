using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Media;
using Tessel.App.ViewModels;
using Tessel.Core;

namespace Tessel.App.Views;

/// <summary>
/// Renders the binary split-tree multi-pane workspace (visible whenever multiple panes or a remote pane is open),
/// including slim 22px Obsidian pane headers, active focus borders, dimmed RECONNECTING state, and draggable 4px splitters.
/// </summary>
public sealed class WorkspacePaneHost : Panel
{
    private readonly Dictionary<string, Border> _paneContainers = new(StringComparer.Ordinal);
    private readonly Dictionary<string, Border> _splitterElements = new(StringComparer.Ordinal);
    private WorkspaceViewModel? _workspace;
    private WorkspaceLayoutPlan? _lastPlan;
    private string? _draggingSplitId;

    public WorkspacePaneHost()
    {
        ClipToBounds = true;
        SnapsToDevicePixels = true;
        DataContextChanged += OnDataContextChanged;
    }

    private void OnDataContextChanged(object sender, DependencyPropertyChangedEventArgs e)
    {
        if (_workspace is not null)
        {
            _workspace.WorkspaceLayoutChanged -= OnWorkspaceLayoutChanged;
        }

        _workspace = DataContext as WorkspaceViewModel;
        if (_workspace is not null)
        {
            _workspace.WorkspaceLayoutChanged += OnWorkspaceLayoutChanged;
            RebuildChildren();
        }
    }

    private void OnWorkspaceLayoutChanged(object? sender, EventArgs e)
    {
        RebuildChildren();
        InvalidateMeasure();
        InvalidateArrange();
    }

    private void RebuildChildren()
    {
        if (_workspace is null || !_workspace.ShowPaneHeaders)
        {
            Children.Clear();
            _paneContainers.Clear();
            _splitterElements.Clear();
            return;
        }

        double w = ActualWidth > 1 ? ActualWidth : 1200;
        double h = ActualHeight > 1 ? ActualHeight : 720;
        WorkspaceLayoutPlan plan = PaneWorkspaceEngine.ComputeLayout(_workspace.WorkspaceState, w, h);

        // Remove stale pane visual wrappers
        var livePaneIds = plan.Panes.Select(p => p.PaneId).ToHashSet(StringComparer.Ordinal);
        foreach (string stale in _paneContainers.Keys.Where(id => !livePaneIds.Contains(id)).ToArray())
        {
            Children.Remove(_paneContainers[stale]);
            _paneContainers.Remove(stale);
        }

        // Remove stale splitter visuals
        var liveSplitIds = plan.Splitters.Select(s => s.SplitId).ToHashSet(StringComparer.Ordinal);
        foreach (string stale in _splitterElements.Keys.Where(id => !liveSplitIds.Contains(id)).ToArray())
        {
            Children.Remove(_splitterElements[stale]);
            _splitterElements.Remove(stale);
        }

        // Materialize missing pane shells
        foreach (PaneRect rect in plan.Panes)
        {
            if (!_paneContainers.ContainsKey(rect.PaneId))
            {
                DevicePaneViewModel? paneVm = _workspace.GetPaneForDevice(rect.DeviceId);
                if (paneVm is null) continue;
                Border container = BuildPaneContainer(rect.PaneId, paneVm);
                _paneContainers[rect.PaneId] = container;
                Children.Add(container);
            }
        }

        // Materialize missing draggable splitters
        foreach (SplitterRect split in plan.Splitters)
        {
            if (!_splitterElements.ContainsKey(split.SplitId))
            {
                Border splitter = BuildSplitter(split.SplitId, split.Axis);
                _splitterElements[split.SplitId] = splitter;
                Children.Add(splitter);
            }
            else
            {
                _splitterElements[split.SplitId].Cursor = split.Axis == SplitAxis.Horizontal ? Cursors.SizeWE : Cursors.SizeNS;
            }
        }
    }

    protected override Size MeasureOverride(Size availableSize)
    {
        double w = double.IsInfinity(availableSize.Width) ? 1200.0 : Math.Max(0.0, availableSize.Width);
        double h = double.IsInfinity(availableSize.Height) ? 720.0 : Math.Max(0.0, availableSize.Height);

        if (_workspace is null || !_workspace.ShowPaneHeaders || w <= 0 || h <= 0)
        {
            return new Size(w, h);
        }

        WorkspaceLayoutPlan plan = PaneWorkspaceEngine.ComputeLayout(_workspace.WorkspaceState, w, h);
        _lastPlan = plan;

        foreach (PaneRect rect in plan.Panes)
        {
            if (_paneContainers.TryGetValue(rect.PaneId, out Border? container))
            {
                if (_workspace.GetPaneForDevice(rect.DeviceId) is DevicePaneViewModel paneVm)
                {
                    double contentH = Math.Max(1.0, rect.Height - PaneWorkspaceEngine.PaneHeaderHeight);
                    paneVm.Dashboard.UpdateViewportSize(rect.Width, contentH);
                }
                container.Measure(new Size(rect.Width, rect.Height));
            }
        }

        foreach (SplitterRect split in plan.Splitters)
        {
            if (_splitterElements.TryGetValue(split.SplitId, out Border? el))
            {
                el.Measure(new Size(split.Width, split.Height));
            }
        }

        return new Size(w, h);
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        if (_workspace is null || !_workspace.ShowPaneHeaders || finalSize.Width <= 0 || finalSize.Height <= 0)
        {
            return finalSize;
        }

        WorkspaceLayoutPlan plan = PaneWorkspaceEngine.ComputeLayout(_workspace.WorkspaceState, finalSize.Width, finalSize.Height);
        _lastPlan = plan;

        foreach (PaneRect rect in plan.Panes)
        {
            if (_paneContainers.TryGetValue(rect.PaneId, out Border? container))
            {
                container.Arrange(new Rect(rect.X, rect.Y, rect.Width, rect.Height));
            }
        }

        foreach (SplitterRect split in plan.Splitters)
        {
            if (_splitterElements.TryGetValue(split.SplitId, out Border? el))
            {
                el.Arrange(new Rect(split.X, split.Y, split.Width, split.Height));
            }
        }

        return finalSize;
    }

    private Border BuildPaneContainer(string paneId, DevicePaneViewModel paneVm)
    {
        var outer = new Border
        {
            DataContext = paneVm,
            BorderThickness = new Thickness(1),
            SnapsToDevicePixels = true
        };
        outer.SetResourceReference(Border.BackgroundProperty, "CanvasBrush");

        // Active focus accent border (dynamic so theme/accent switches apply immediately)
        var borderStyle = new Style(typeof(Border));
        borderStyle.Setters.Add(new Setter(Border.BorderBrushProperty, new DynamicResourceExtension("HairlineBorderBrush")));
        var focusTrigger = new DataTrigger { Binding = new Binding(nameof(DevicePaneViewModel.IsFocused)), Value = true };
        focusTrigger.Setters.Add(new Setter(Border.BorderBrushProperty, new DynamicResourceExtension("SeverityNominalBrush")));
        borderStyle.Triggers.Add(focusTrigger);
        outer.Style = borderStyle;

        outer.PreviewMouseDown += (_, _) => _workspace?.FocusPane(paneId);

        var grid = new Grid();
        grid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(PaneWorkspaceEngine.PaneHeaderHeight) });
        grid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });

        // Slim 22px Obsidian Pane Header
        var header = new Border
        {
            BorderThickness = new Thickness(0, 0, 0, 1),
            Padding = new Thickness(7, 0, 4, 0)
        };
        header.SetResourceReference(Border.BackgroundProperty, "SecondarySurfaceBrush");
        header.SetResourceReference(Border.BorderBrushProperty, "HairlineBorderBrush");
        Grid.SetRow(header, 0);

        var dock = new DockPanel { LastChildFill = true };

        var rightPanel = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        DockPanel.SetDock(rightPanel, Dock.Right);

        var updateBtn = new Button
        {
            Content = "↑ UPDATE",
            Height = 16,
            FontFamily = TryFindResource("MonoFontFamily") as FontFamily ?? new FontFamily("Consolas"),
            FontSize = 8.5,
            FontWeight = FontWeights.SemiBold,
            Padding = new Thickness(5, 0, 5, 0),
            Margin = new Thickness(0, 0, 5, 0),
            BorderThickness = new Thickness(1),
            ToolTip = "Update remote tessel-agent via SSH",
            Cursor = Cursors.Hand
        };
        updateBtn.SetResourceReference(Control.BackgroundProperty, "WarmFillBrush");
        updateBtn.SetResourceReference(Control.BorderBrushProperty, "SeverityWarmBrush");
        updateBtn.SetResourceReference(Control.ForegroundProperty, "SeverityWarmBrush");
        updateBtn.SetBinding(VisibilityProperty, new Binding(nameof(DevicePaneViewModel.IsUpdateAvailable))
        {
            Converter = BoolToVisibilityConverter.Instance
        });
        updateBtn.Click += (_, e) =>
        {
            e.Handled = true;
            _workspace?.OpenSshUpdateForDevice(paneVm.DeviceId);
        };
        rightPanel.Children.Add(updateBtn);

        var repairBtn = new Button
        {
            Content = "RE-PAIR",
            Height = 16,
            FontFamily = TryFindResource("MonoFontFamily") as FontFamily ?? new FontFamily("Consolas"),
            FontSize = 8.5,
            FontWeight = FontWeights.SemiBold,
            Padding = new Thickness(5, 0, 5, 0),
            Margin = new Thickness(0, 0, 5, 0),
            BorderThickness = new Thickness(1),
            ToolTip = "Re-verify TLS fingerprint and pairing token",
            Cursor = Cursors.Hand
        };
        repairBtn.SetResourceReference(Control.BackgroundProperty, "HotFillBrush");
        repairBtn.SetResourceReference(Control.BorderBrushProperty, "SeverityHotBrush");
        repairBtn.SetResourceReference(Control.ForegroundProperty, "SeverityHotBrush");
        repairBtn.SetBinding(VisibilityProperty, new Binding(nameof(DevicePaneViewModel.NeedsRepair))
        {
            Converter = BoolToVisibilityConverter.Instance
        });
        repairBtn.Click += (_, e) =>
        {
            e.Handled = true;
            if (_workspace is not null)
            {
                _ = _workspace.BeginRepairSavedDeviceAsync(paneVm.DeviceId);
            }
        };
        rightPanel.Children.Add(repairBtn);

        var statusText = new TextBlock
        {
            FontFamily = TryFindResource("MonoFontFamily") as FontFamily ?? new FontFamily("Consolas"),
            FontSize = 9.5,
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(0, 0, 6, 0)
        };
        statusText.SetResourceReference(TextBlock.ForegroundProperty, "SecondaryTextBrush");
        statusText.SetBinding(TextBlock.TextProperty, new Binding(nameof(DevicePaneViewModel.StatusBadgeText)));
        rightPanel.Children.Add(statusText);

        var maxBtn = new Button
        {
            Width = 18,
            Height = 16,
            FontSize = 9.5,
            Padding = new Thickness(0),
            Background = Brushes.Transparent,
            BorderThickness = new Thickness(0),
            ToolTip = "Maximize / Restore Pane (Ctrl+E)",
            Cursor = Cursors.Hand
        };
        maxBtn.SetResourceReference(Control.ForegroundProperty, "MutedTextBrush");
        var maxStyle = new Style(typeof(Button));
        maxStyle.Setters.Add(new Setter(ContentControl.ContentProperty, "□"));
        var maxTrigger = new DataTrigger { Binding = new Binding(nameof(DevicePaneViewModel.IsMaximized)), Value = true };
        maxTrigger.Setters.Add(new Setter(ContentControl.ContentProperty, "❐"));
        maxStyle.Triggers.Add(maxTrigger);
        maxBtn.Style = maxStyle;
        maxBtn.Click += (_, e) =>
        {
            e.Handled = true;
            _workspace?.FocusPane(paneId);
            _workspace?.ToggleMaximizeFocusedPane();
        };
        rightPanel.Children.Add(maxBtn);

        var closeBtn = new Button
        {
            Content = "✕",
            Width = 18,
            Height = 16,
            FontSize = 9.5,
            Padding = new Thickness(0),
            Background = Brushes.Transparent,
            BorderThickness = new Thickness(0),
            ToolTip = "Close Pane (Ctrl+W)",
            Cursor = Cursors.Hand
        };
        closeBtn.SetResourceReference(Control.ForegroundProperty, "MutedTextBrush");
        closeBtn.Click += (_, e) =>
        {
            e.Handled = true;
            _workspace?.ClosePane(paneId);
        };
        rightPanel.Children.Add(closeBtn);
        dock.Children.Add(rightPanel);

        var leftPanel = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        var dot = new Border
        {
            Width = 6,
            Height = 6,
            CornerRadius = new CornerRadius(3),
            Margin = new Thickness(0, 0, 6, 0),
            VerticalAlignment = VerticalAlignment.Center
        };
        var dotStyle = new Style(typeof(Border));
        dotStyle.Setters.Add(new Setter(Border.BackgroundProperty, new DynamicResourceExtension("SeverityNominalBrush")));
        var dimDotTrigger = new DataTrigger { Binding = new Binding(nameof(DevicePaneViewModel.IsDimmed)), Value = true };
        dimDotTrigger.Setters.Add(new Setter(Border.BackgroundProperty, new DynamicResourceExtension("SeverityWarmBrush")));
        dotStyle.Triggers.Add(dimDotTrigger);
        dot.Style = dotStyle;
        leftPanel.Children.Add(dot);

        var nameText = new TextBlock
        {
            FontFamily = TryFindResource("MonoFontFamily") as FontFamily ?? new FontFamily("Consolas"),
            FontSize = 10.5,
            FontWeight = FontWeights.SemiBold,
            VerticalAlignment = VerticalAlignment.Center,
            TextTrimming = TextTrimming.CharacterEllipsis
        };
        nameText.SetResourceReference(TextBlock.ForegroundProperty, "PrimaryTextBrush");
        nameText.SetBinding(TextBlock.TextProperty, new Binding(nameof(DevicePaneViewModel.DisplayName)));
        leftPanel.Children.Add(nameText);

        var osText = new TextBlock
        {
            FontFamily = TryFindResource("MonoFontFamily") as FontFamily ?? new FontFamily("Consolas"),
            FontSize = 9.5,
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(6, 0, 0, 0)
        };
        osText.SetResourceReference(TextBlock.ForegroundProperty, "MutedTextBrush");
        osText.SetBinding(TextBlock.TextProperty, new Binding(nameof(DevicePaneViewModel.OsTag)));
        leftPanel.Children.Add(osText);

        dock.Children.Add(leftPanel);
        header.Child = dock;
        grid.Children.Add(header);

        // Adaptive BentoGrid / MiniStrip surface scoped to this pane's DashboardViewModel
        var contentHost = new Grid { DataContext = paneVm.Dashboard };
        Grid.SetRow(contentHost, 1);

        var dimStyle = new Style(typeof(Grid));
        dimStyle.Setters.Add(new Setter(OpacityProperty, 1.0));
        var dimTrigger = new DataTrigger
        {
            Binding = new Binding(nameof(DevicePaneViewModel.IsDimmed)) { Source = paneVm },
            Value = true
        };
        dimTrigger.Setters.Add(new Setter(OpacityProperty, 0.45));
        dimStyle.Triggers.Add(dimTrigger);
        contentHost.Style = dimStyle;

        var bento = new BentoGridView();
        bento.SetBinding(VisibilityProperty, new Binding(nameof(DashboardViewModel.IsMiniStrip))
        {
            Converter = BoolToVisibilityConverter.Instance,
            ConverterParameter = "Invert"
        });
        var mini = new MiniStripView();
        mini.SetBinding(VisibilityProperty, new Binding(nameof(DashboardViewModel.IsMiniStrip))
        {
            Converter = BoolToVisibilityConverter.Instance
        });

        contentHost.Children.Add(bento);
        contentHost.Children.Add(mini);
        grid.Children.Add(contentHost);

        outer.Child = grid;
        return outer;
    }

    private Border BuildSplitter(string splitId, SplitAxis axis)
    {
        var splitter = new Border
        {
            Cursor = axis == SplitAxis.Horizontal ? Cursors.SizeWE : Cursors.SizeNS
        };
        splitter.SetResourceReference(Border.BackgroundProperty, "HairlineBorderBrush");

        splitter.MouseLeftButtonDown += (s, e) =>
        {
            _draggingSplitId = splitId;
            splitter.CaptureMouse();
            e.Handled = true;
        };

        splitter.MouseMove += (s, e) =>
        {
            if (_draggingSplitId != splitId || _workspace is null || _lastPlan is null) return;
            SplitterRect? rect = _lastPlan.Splitters.FirstOrDefault(sp => sp.SplitId == splitId);
            if (rect is null || rect.Value.SplitId != splitId) return;

            Point pos = e.GetPosition(this);
            double ratio = rect.Value.Axis == SplitAxis.Horizontal
                ? (pos.X - rect.Value.ParentX) / Math.Max(1.0, rect.Value.ParentWidth - PaneWorkspaceEngine.SplitterThickness)
                : (pos.Y - rect.Value.ParentY) / Math.Max(1.0, rect.Value.ParentHeight - PaneWorkspaceEngine.SplitterThickness);
            _workspace.SetSplitRatio(splitId, ratio);
        };

        splitter.MouseLeftButtonUp += (s, e) =>
        {
            if (_draggingSplitId == splitId)
            {
                _draggingSplitId = null;
                splitter.ReleaseMouseCapture();
                e.Handled = true;
            }
        };

        return splitter;
    }
}
