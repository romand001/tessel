using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;

namespace Tessel.App.Views;

/// <summary>
/// Strictly read-only Process Detail modal overlay displaying live metrics for a single PID.
/// </summary>
public partial class ProcessDetailModal : UserControl
{
    public ProcessDetailModal()
    {
        InitializeComponent();
        IsVisibleChanged += OnIsVisibleChanged;
    }

    public event EventHandler? CloseRequested;

    private void OnIsVisibleChanged(object sender, DependencyPropertyChangedEventArgs e)
    {
        if (e.NewValue is true)
        {
            Dispatcher.BeginInvoke(() =>
            {
                Focus();
                Keyboard.Focus(this);
            }, System.Windows.Threading.DispatcherPriority.Input);
        }
    }

    private void OnModalPreviewKeyDown(object sender, KeyEventArgs e)
    {
        Key actualKey = e.Key == Key.System ? e.SystemKey : e.Key;
        if (actualKey == Key.Escape ||
            (actualKey == Key.W && Keyboard.Modifiers.HasFlag(ModifierKeys.Control)))
        {
            CloseRequested?.Invoke(this, EventArgs.Empty);
            e.Handled = true;
        }
    }

    private void OnBackdropMouseDown(object sender, MouseButtonEventArgs e)
    {
        CloseRequested?.Invoke(this, EventArgs.Empty);
        e.Handled = true;
    }

    private void OnCardMouseDown(object sender, MouseButtonEventArgs e)
    {
        e.Handled = true;
    }
}
