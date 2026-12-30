using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;

namespace Tessel.Linux.App.Views;

/// <summary>
/// Strictly read-only Process Detail modal overlay with PID-reuse protection and Esc/Ctrl+W dismissal.
/// </summary>
public partial class ProcessDetailModal : UserControl
{
    public ProcessDetailModal()
    {
        InitializeComponent();
        AddHandler(KeyDownEvent, OnModalTunnelKeyDown, RoutingStrategies.Tunnel);
    }

    public event EventHandler? CloseRequested;

    private void OnModalTunnelKeyDown(object? sender, KeyEventArgs e)
    {
        if (e.Key == Key.Escape || (e.KeyModifiers.HasFlag(KeyModifiers.Control) && e.Key == Key.W))
        {
            CloseRequested?.Invoke(this, EventArgs.Empty);
            e.Handled = true;
        }
    }

    private void OnBackdropPointerPressed(object? sender, PointerPressedEventArgs e)
    {
        CloseRequested?.Invoke(this, EventArgs.Empty);
        e.Handled = true;
    }

    private void OnCardPointerPressed(object? sender, PointerPressedEventArgs e)
    {
        e.Handled = true;
    }
}
