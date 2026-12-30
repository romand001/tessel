using System.ComponentModel;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Controls.Templates;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Tessel.App.ViewModels;
using Tessel.Core;

namespace Tessel.Linux.App.Views;

/// <summary>
/// Six-tab left-rail Settings modal overlay with live-apply controls, lazy per-tab visual materialization,
/// and click-to-record shortcut capture.
/// </summary>
public partial class SettingsModal : UserControl
{
    private readonly Dictionary<SettingsTabId, Control> _materializedTabs = new();
    private SettingsViewModel? _boundVm;

    public SettingsModal()
    {
        InitializeComponent();
        AddHandler(KeyDownEvent, OnModalTunnelKeyDown, RoutingStrategies.Tunnel);
        DataContextChanged += OnDataContextChanged;
        DetachedFromVisualTree += (_, _) => DetachViewModel();
    }

    public event EventHandler? CloseRequested;

    /// <summary>
    /// Number of Settings tab views materialized so far (1 upon initial open; grows lazily per tab visit).
    /// </summary>
    internal int MaterializedTabCount => _materializedTabs.Count;

    internal bool IsTabMaterialized(SettingsTabId tab) => _materializedTabs.ContainsKey(tab);

    private void OnDataContextChanged(object? sender, EventArgs e)
    {
        DetachViewModel();
        _boundVm = DataContext as SettingsViewModel;
        if (_boundVm is not null)
        {
            _boundVm.PropertyChanged += OnViewModelPropertyChanged;
            ShowActiveTab(_boundVm.ActiveTab);
        }
    }

    private void DetachViewModel()
    {
        if (_boundVm is not null)
        {
            _boundVm.PropertyChanged -= OnViewModelPropertyChanged;
            _boundVm = null;
        }
    }

    private void OnViewModelPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (_boundVm is not null && e.PropertyName == nameof(SettingsViewModel.ActiveTab))
        {
            ShowActiveTab(_boundVm.ActiveTab);
        }
    }

    private void ShowActiveTab(SettingsTabId tab)
    {
        if (_boundVm is null) return;

        if (!_materializedTabs.TryGetValue(tab, out Control? view))
        {
            string key = tab switch
            {
                SettingsTabId.General => "GeneralTabTemplate",
                SettingsTabId.Appearance => "AppearanceTabTemplate",
                SettingsTabId.Telemetry => "TelemetryTabTemplate",
                SettingsTabId.Notifications => "NotificationsTabTemplate",
                SettingsTabId.Shortcuts => "ShortcutsTabTemplate",
                SettingsTabId.UpdatesAbout => "UpdatesAboutTabTemplate",
                _ => "GeneralTabTemplate"
            };

            if (Resources.TryGetResource(key, ActualThemeVariant, out object? res) &&
                res is IDataTemplate template &&
                template.Build(_boundVm) is Control built)
            {
                view = built;
                _materializedTabs[tab] = view;
            }
        }

        if (view is not null)
        {
            view.DataContext = _boundVm;
            ActiveTabHost.Content = view;
        }
    }

    private void OnModalTunnelKeyDown(object? sender, KeyEventArgs e)
    {
        if (DataContext is not SettingsViewModel vm) return;

        if (vm.IsRecordingShortcut)
        {
            HandleRecordingKeyDown(e);
            return;
        }

        if (e.Key == Key.Escape)
        {
            e.Handled = true;
            CloseRequested?.Invoke(this, EventArgs.Empty);
        }
    }

    /// <summary>
    /// Captures a keyboard chord while Settings → Shortcuts is actively recording,
    /// even when keyboard focus remains on <see cref="MainWindow"/> after clicking a non-focusable button.
    /// </summary>
    internal void HandleRecordingKeyDown(KeyEventArgs e)
    {
        if (DataContext is not SettingsViewModel vm || !vm.IsRecordingShortcut) return;

        e.Handled = true;

        if (e.Key == Key.Escape)
        {
            vm.CancelRecording();
            return;
        }

        if (e.Key is Key.Back or Key.Delete)
        {
            if (vm.RecordingCommandId is string targetId)
            {
                vm.UnbindCommand(targetId);
            }
            return;
        }

        if (TryBuildChordFromAvaloniaKey(e.KeyModifiers, e.Key, out ShortcutChord chord))
        {
            vm.TryApplyRecordedChord(chord);
        }
    }

    /// <summary>
    /// Converts an Avalonia modifier+key combination into a canonical <see cref="ShortcutChord"/>.
    /// </summary>
    internal static bool TryBuildChordFromAvaloniaKey(KeyModifiers modifiers, Key actualKey, out ShortcutChord chord)
    {
        chord = ShortcutChord.Empty;
        string? token = MapAvaloniaKeyToToken(actualKey);
        if (token is null) return false;

        bool primary = modifiers.HasFlag(KeyModifiers.Control);
        bool alt = modifiers.HasFlag(KeyModifiers.Alt);
        bool shift = modifiers.HasFlag(KeyModifiers.Shift);

        var parts = new List<string>(4);
        if (primary) parts.Add("Primary");
        if (alt) parts.Add("Alt");
        if (shift) parts.Add("Shift");
        parts.Add(token);

        return ShortcutChord.TryParse(string.Join('+', parts), out chord);
    }

    private static string? MapAvaloniaKeyToToken(Key key)
    {
        if (key is >= Key.A and <= Key.Z)
        {
            return key.ToString();
        }

        if (key is >= Key.D0 and <= Key.D9)
        {
            return ((char)('0' + (key - Key.D0))).ToString();
        }

        if (key is >= Key.F1 and <= Key.F12)
        {
            return key.ToString();
        }

        return key switch
        {
            Key.OemComma => "Comma",
            Key.OemPeriod => "Period",
            Key.OemQuestion => "Slash",
            Key.OemPlus or Key.Add => "Plus",
            Key.OemMinus or Key.Subtract => "Minus",
            Key.Left => "Left",
            Key.Right => "Right",
            Key.Up => "Up",
            Key.Down => "Down",
            Key.Space => "Space",
            Key.Tab => "Tab",
            _ => null
        };
    }

    private void OnCloseClick(object? sender, RoutedEventArgs e) =>
        CloseRequested?.Invoke(this, EventArgs.Empty);

    private void OnBackdropPointerPressed(object? sender, PointerPressedEventArgs e)
    {
        CloseRequested?.Invoke(this, EventArgs.Empty);
        e.Handled = true;
    }

    private void OnDialogPointerPressed(object? sender, PointerPressedEventArgs e) =>
        e.Handled = true;

    /// <summary>
    /// Re-synchronizes a dashboard tile chip when <see cref="SettingsViewModel"/> rejects hiding the last visible core tile.
    /// </summary>
    private void OnTileChipIsCheckedChanged(object? sender, RoutedEventArgs e)
    {
        if (sender is not ToggleButton chip || chip.Tag is not DashboardTileId tileId) return;

        Dispatcher.UIThread.Post(() =>
        {
            if (DataContext is not SettingsViewModel vm) return;

            bool expected = tileId switch
            {
                DashboardTileId.Cpu => vm.ShowCpuTile,
                DashboardTileId.Gpu => vm.ShowGpuTile,
                DashboardTileId.Memory => vm.ShowMemoryTile,
                DashboardTileId.ThermalsPower => vm.ShowThermalsPowerTile,
                DashboardTileId.Storage => vm.ShowStorageTile,
                DashboardTileId.Network => vm.ShowNetworkTile,
                DashboardTileId.Npu => vm.ShowNpuTile,
                _ => true
            };

            if (chip.IsChecked != expected)
            {
                chip.IsChecked = expected;
            }
        });
    }
}
