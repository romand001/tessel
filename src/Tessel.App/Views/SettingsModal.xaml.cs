using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using Tessel.App.ViewModels;
using Tessel.Core;

namespace Tessel.App.Views;

/// <summary>
/// Six-tab left-rail Settings modal overlay with live-apply controls, lazy per-tab visual materialization,
/// and click-to-record shortcut capture.
/// </summary>
public partial class SettingsModal : UserControl
{
    private readonly Dictionary<SettingsTabId, FrameworkElement> _materializedTabs = new();
    private SettingsViewModel? _boundVm;

    public SettingsModal()
    {
        InitializeComponent();
        DataContextChanged += OnDataContextChanged;
        Unloaded += OnUnloaded;
    }

    public event EventHandler? CloseRequested;

    /// <summary>
    /// Number of Settings tab views materialized so far (1 upon initial open; grows lazily as tabs are visited).
    /// </summary>
    internal int MaterializedTabCount => _materializedTabs.Count;

    internal bool IsTabMaterialized(SettingsTabId tab) => _materializedTabs.ContainsKey(tab);

    private void OnDataContextChanged(object sender, DependencyPropertyChangedEventArgs e)
    {
        if (_boundVm is not null)
        {
            _boundVm.PropertyChanged -= OnViewModelPropertyChanged;
        }

        _boundVm = DataContext as SettingsViewModel;
        if (_boundVm is not null)
        {
            _boundVm.PropertyChanged += OnViewModelPropertyChanged;
            ShowActiveTab(_boundVm.ActiveTab);
        }
    }

    private void OnUnloaded(object sender, RoutedEventArgs e)
    {
        if (_boundVm is not null)
        {
            _boundVm.PropertyChanged -= OnViewModelPropertyChanged;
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
        if (!_materializedTabs.TryGetValue(tab, out FrameworkElement? view))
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

            if (Resources[key] is DataTemplate template && template.LoadContent() is FrameworkElement loaded)
            {
                view = loaded;
                _materializedTabs[tab] = view;
            }
        }

        if (view is not null)
        {
            view.DataContext = _boundVm;
            ActiveTabHost.Content = view;
        }
    }

    private void OnModalPreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (DataContext is not SettingsViewModel vm) return;

        // While recording a shortcut, intercept keys before closing Settings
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

        Key actualKey = e.Key == Key.System ? e.SystemKey : e.Key;
        e.Handled = true;

        if (actualKey == Key.Escape)
        {
            vm.CancelRecording();
            return;
        }

        if (actualKey is Key.Back or Key.Delete)
        {
            if (vm.RecordingCommandId is string targetId)
            {
                vm.UnbindCommand(targetId);
            }
            return;
        }

        if (TryBuildChordFromWpfKey(Keyboard.Modifiers, actualKey, out ShortcutChord chord))
        {
            vm.TryApplyRecordedChord(chord);
        }
    }

    /// <summary>
    /// Converts a WPF modifier+key combination into a canonical <see cref="ShortcutChord"/>.
    /// </summary>
    internal static bool TryBuildChordFromWpfKey(ModifierKeys modifiers, Key actualKey, out ShortcutChord chord)
    {
        chord = ShortcutChord.Empty;
        string? token = MapWpfKeyToToken(actualKey);
        if (token is null)
        {
            return false;
        }

        bool primary = modifiers.HasFlag(ModifierKeys.Control);
        bool alt = modifiers.HasFlag(ModifierKeys.Alt);
        bool shift = modifiers.HasFlag(ModifierKeys.Shift);

        var parts = new List<string>(4);
        if (primary) parts.Add("Primary");
        if (alt) parts.Add("Alt");
        if (shift) parts.Add("Shift");
        parts.Add(token);

        return ShortcutChord.TryParse(string.Join('+', parts), out chord);
    }

    private static string? MapWpfKeyToToken(Key key)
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

    private void OnCloseClick(object sender, RoutedEventArgs e)
    {
        CloseRequested?.Invoke(this, EventArgs.Empty);
    }

    private void OnBackdropMouseDown(object sender, MouseButtonEventArgs e)
    {
        CloseRequested?.Invoke(this, EventArgs.Empty);
    }

    private void OnDialogMouseDown(object sender, MouseButtonEventArgs e)
    {
        e.Handled = true;
    }
}
