using System.ComponentModel;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Data;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Markup.Xaml.MarkupExtensions;
using Avalonia.Media;
using Tessel.App.ViewModels;
using Tessel.Core;
using Tessel.Linux.App.Converters;

namespace Tessel.Linux.App.Views;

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
        DataContextChanged += OnDataContextChanged;
    }

    private void OnDataContextChanged(object? sender, EventArgs e)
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

        double w = Bounds.Width > 1 ? Bounds.Width : 1200;
        double h = Bounds.Height > 1 ? Bounds.Height : 720;
        WorkspaceLayoutPlan plan = PaneWorkspaceEngine.ComputeLayout(_workspace.WorkspaceState, w, h);

        var livePaneIds = plan.Panes.Select(p => p.PaneId).ToHashSet(StringComparer.Ordinal);
        foreach (string stale in _paneContainers.Keys.Where(id => !livePaneIds.Contains(id)).ToArray())
        {
            Children.Remove(_paneContainers[stale]);
            _paneContainers.Remove(stale);
        }

        var liveSplitIds = plan.Splitters.Select(s => s.SplitId).ToHashSet(StringComparer.Ordinal);
        foreach (string stale in _splitterElements.Keys.Where(id => !liveSplitIds.Contains(id)).ToArray())
        {
            Children.Remove(_splitterElements[stale]);
            _splitterElements.Remove(stale);
        }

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
                _splitterElements[split.SplitId].Cursor = new Cursor(
                    split.Axis == SplitAxis.Horizontal ? StandardCursorType.SizeWestEast : StandardCursorType.SizeNorthSouth);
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
            BorderThickness = new Thickness(1)
        };
        outer[!Border.BackgroundProperty] = new DynamicResourceExtension("CanvasBrush");

        void SyncFocusBorder() =>
            outer[!Border.BorderBrushProperty] = new DynamicResourceExtension(
                paneVm.IsFocused ? "SeverityNominalBrush" : "HairlineBorderBrush");

        SyncFocusBorder();
        outer.PointerPressed += (_, _) => _workspace?.FocusPane(paneId);

        var grid = new Grid
        {
            RowDefinitions =
            {
                new RowDefinition(PaneWorkspaceEngine.PaneHeaderHeight, GridUnitType.Pixel),
                new RowDefinition(1, GridUnitType.Star)
            }
        };

        // Slim 22px Obsidian Pane Header
        var header = new Border
        {
            BorderThickness = new Thickness(0, 0, 0, 1),
            Padding = new Thickness(7, 0, 4, 0)
        };
        header[!Border.BackgroundProperty] = new DynamicResourceExtension("SecondarySurfaceBrush");
        header[!Border.BorderBrushProperty] = new DynamicResourceExtension("HairlineBorderBrush");
        Grid.SetRow(header, 0);

        var dock = new DockPanel { LastChildFill = true };

        var rightPanel = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            VerticalAlignment = VerticalAlignment.Center
        };
        DockPanel.SetDock(rightPanel, Dock.Right);

        var updateBtn = new Button
        {
            Content = "↑ UPDATE",
            Height = 16,
            FontSize = 8.5,
            FontWeight = FontWeight.SemiBold,
            Padding = new Thickness(5, 0),
            Margin = new Thickness(0, 0, 5, 0),
            Classes = { "pillToggle", "warn" }
        };
        ToolTip.SetTip(updateBtn, "Update remote tessel-agent via SSH");
        updateBtn.Bind(IsVisibleProperty, new Binding(nameof(DevicePaneViewModel.IsUpdateAvailable)));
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
            FontSize = 8.5,
            FontWeight = FontWeight.SemiBold,
            Padding = new Thickness(5, 0),
            Margin = new Thickness(0, 0, 5, 0),
            Classes = { "pillToggle", "danger" }
        };
        ToolTip.SetTip(repairBtn, "Re-verify TLS fingerprint and pairing token");
        repairBtn.Bind(IsVisibleProperty, new Binding(nameof(DevicePaneViewModel.NeedsRepair)));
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
            Classes = { "mono" },
            FontSize = 9.5,
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(0, 0, 6, 0)
        };
        statusText[!TextBlock.ForegroundProperty] = new DynamicResourceExtension("SecondaryTextBrush");
        statusText.Bind(TextBlock.TextProperty, new Binding(nameof(DevicePaneViewModel.StatusBadgeText)));
        rightPanel.Children.Add(statusText);

        var maxBtn = new Button
        {
            Width = 18,
            Height = 16,
            FontSize = 9.5,
            Padding = new Thickness(0),
            Classes = { "pillToggle" }
        };
        ToolTip.SetTip(maxBtn, "Maximize / Restore Pane (Ctrl+E)");
        maxBtn.Bind(ContentControl.ContentProperty, new Binding(nameof(DevicePaneViewModel.IsMaximized))
        {
            Converter = BoolToActiveTextConverter.Instance,
            ConverterParameter = "□|❐"
        });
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
            Classes = { "pillToggle" }
        };
        ToolTip.SetTip(closeBtn, "Close Pane (Ctrl+W)");
        closeBtn.Click += (_, e) =>
        {
            e.Handled = true;
            _workspace?.ClosePane(paneId);
        };
        rightPanel.Children.Add(closeBtn);
        dock.Children.Add(rightPanel);

        var leftPanel = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            VerticalAlignment = VerticalAlignment.Center
        };

        var dot = new Border
        {
            Width = 6,
            Height = 6,
            CornerRadius = new CornerRadius(3),
            Margin = new Thickness(0, 0, 6, 0),
            VerticalAlignment = VerticalAlignment.Center
        };
        void SyncDotBrush() =>
            dot[!Border.BackgroundProperty] = new DynamicResourceExtension(
                paneVm.IsDimmed ? "SeverityWarmBrush" : "SeverityNominalBrush");
        SyncDotBrush();
        leftPanel.Children.Add(dot);

        var nameText = new TextBlock
        {
            Classes = { "mono" },
            FontSize = 10.5,
            FontWeight = FontWeight.SemiBold,
            VerticalAlignment = VerticalAlignment.Center
        };
        nameText[!TextBlock.ForegroundProperty] = new DynamicResourceExtension("PrimaryTextBrush");
        nameText.Bind(TextBlock.TextProperty, new Binding(nameof(DevicePaneViewModel.DisplayName)));
        leftPanel.Children.Add(nameText);

        var osText = new TextBlock
        {
            Classes = { "mono" },
            FontSize = 9.5,
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(6, 0, 0, 0)
        };
        osText[!TextBlock.ForegroundProperty] = new DynamicResourceExtension("MutedTextBrush");
        osText.Bind(TextBlock.TextProperty, new Binding(nameof(DevicePaneViewModel.OsTag)));
        leftPanel.Children.Add(osText);

        dock.Children.Add(leftPanel);
        header.Child = dock;
        grid.Children.Add(header);

        // Adaptive BentoGrid / MiniStrip surface scoped to this pane's DashboardViewModel
        var contentHost = new Grid
        {
            DataContext = paneVm.Dashboard,
            Opacity = paneVm.IsDimmed ? 0.45 : 1.0
        };
        Grid.SetRow(contentHost, 1);

        var bento = new BentoGridView();
        bento.Bind(IsVisibleProperty, new Binding(nameof(DashboardViewModel.IsMiniStrip))
        {
            Converter = InvertBoolConverter.Instance
        });
        var mini = new MiniStripView();
        mini.Bind(IsVisibleProperty, new Binding(nameof(DashboardViewModel.IsMiniStrip)));

        contentHost.Children.Add(bento);
        contentHost.Children.Add(mini);
        grid.Children.Add(contentHost);

        PropertyChangedEventHandler handler = (_, e) =>
        {
            if (e.PropertyName == nameof(DevicePaneViewModel.IsFocused))
            {
                SyncFocusBorder();
            }
            else if (e.PropertyName == nameof(DevicePaneViewModel.IsDimmed))
            {
                SyncDotBrush();
                contentHost.Opacity = paneVm.IsDimmed ? 0.45 : 1.0;
            }
        };
        paneVm.PropertyChanged += handler;
        outer.DetachedFromVisualTree += (_, _) => paneVm.PropertyChanged -= handler;

        outer.Child = grid;
        return outer;
    }

    private Border BuildSplitter(string splitId, SplitAxis axis)
    {
        var splitter = new Border
        {
            Cursor = new Cursor(axis == SplitAxis.Horizontal ? StandardCursorType.SizeWestEast : StandardCursorType.SizeNorthSouth)
        };
        splitter[!Border.BackgroundProperty] = new DynamicResourceExtension("HairlineBorderBrush");

        splitter.PointerPressed += (_, e) =>
        {
            if (!e.GetCurrentPoint(splitter).Properties.IsLeftButtonPressed) return;
            _draggingSplitId = splitId;
            e.Pointer.Capture(splitter);
            e.Handled = true;
        };

        splitter.PointerMoved += (_, e) =>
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

        splitter.PointerReleased += (_, e) =>
        {
            if (_draggingSplitId == splitId)
            {
                _draggingSplitId = null;
                e.Pointer.Capture(null);
                e.Handled = true;
            }
        };

        return splitter;
    }
}
