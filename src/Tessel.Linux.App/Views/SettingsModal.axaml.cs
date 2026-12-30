using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Tessel.App.ViewModels;
using Tessel.Core;

namespace Tessel.Linux.App.Views;

/// <summary>
/// Six-tab left-rail Settings modal overlay with live-apply controls and click-to-record shortcut capture.
/// </summary>
public partial class SettingsModal : UserControl
{
    public SettingsModal()
    {
        InitializeComponent();
        AddHandler(KeyDownEvent, OnModalTunnelKeyDown, RoutingStrategies.Tunnel);
    }

    public event EventHandler? CloseRequested;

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
}
