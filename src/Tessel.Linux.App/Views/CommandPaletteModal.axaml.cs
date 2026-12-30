using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Tessel.App.ViewModels;

namespace Tessel.Linux.App.Views;

/// <summary>
/// VS Code-style Ctrl+Shift+P Command Palette modal overlay with fuzzy search and MRU ranking.
/// </summary>
public partial class CommandPaletteModal : UserControl
{
    public CommandPaletteModal()
    {
        InitializeComponent();
        AddHandler(KeyDownEvent, OnModalTunnelKeyDown, RoutingStrategies.Tunnel);
        CommandsList.PointerReleased += OnCommandListPointerReleased;
    }

    public event EventHandler<string>? CommandActivated;
    public event EventHandler? CloseRequested;

    public void FocusSearchInput()
    {
        Dispatcher.UIThread.Post(() =>
        {
            SearchInput.Focus();
            SearchInput.SelectAll();
        }, DispatcherPriority.Input);
    }

    private void OnModalTunnelKeyDown(object? sender, KeyEventArgs e)
    {
        if (DataContext is not CommandPaletteViewModel vm) return;

        switch (e.Key)
        {
            case Key.Up:
                vm.MoveSelection(-1);
                if (vm.SelectedItem is not null) CommandsList.ScrollIntoView(vm.SelectedItem);
                e.Handled = true;
                break;

            case Key.Down:
                vm.MoveSelection(1);
                if (vm.SelectedItem is not null) CommandsList.ScrollIntoView(vm.SelectedItem);
                e.Handled = true;
                break;

            case Key.Enter:
                if (vm.SelectedItem is not null)
                {
                    CommandActivated?.Invoke(this, vm.SelectedItem.Id);
                    e.Handled = true;
                }
                break;

            case Key.Escape:
                CloseRequested?.Invoke(this, EventArgs.Empty);
                e.Handled = true;
                break;
        }
    }

    private void OnCommandListPointerReleased(object? sender, PointerReleasedEventArgs e)
    {
        if (e.InitialPressMouseButton == MouseButton.Left &&
            DataContext is CommandPaletteViewModel { SelectedItem: { } item })
        {
            CommandActivated?.Invoke(this, item.Id);
            e.Handled = true;
        }
    }

    private void OnCommandDoubleTapped(object? sender, TappedEventArgs e)
    {
        if (DataContext is CommandPaletteViewModel { SelectedItem: { } item })
        {
            CommandActivated?.Invoke(this, item.Id);
            e.Handled = true;
        }
    }

    private void OnBackdropPointerPressed(object? sender, PointerPressedEventArgs e)
    {
        CloseRequested?.Invoke(this, EventArgs.Empty);
        e.Handled = true;
    }

    private void OnDialogPointerPressed(object? sender, PointerPressedEventArgs e)
    {
        e.Handled = true;
    }
}
