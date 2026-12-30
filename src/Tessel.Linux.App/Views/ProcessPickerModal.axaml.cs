using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Tessel.App.ViewModels;

namespace Tessel.Linux.App.Views;

/// <summary>
/// Searchable Ctrl+P Process Picker overlay with Alt+Left/Right sort cycling and keyboard selection.
/// </summary>
public partial class ProcessPickerModal : UserControl
{
    public ProcessPickerModal()
    {
        InitializeComponent();
        AddHandler(KeyDownEvent, OnModalTunnelKeyDown, RoutingStrategies.Tunnel);
        ProcessListBox.PointerReleased += OnProcessListPointerReleased;
    }

    public event EventHandler<int>? ProcessSelected;
    public event EventHandler? CloseRequested;

    public void FocusSearchInput()
    {
        Dispatcher.UIThread.Post(() =>
        {
            SearchTextBox.Focus();
            SearchTextBox.SelectAll();
        }, DispatcherPriority.Input);
    }

    private void OnModalTunnelKeyDown(object? sender, KeyEventArgs e)
    {
        if (DataContext is not ProcessPickerViewModel vm) return;

        bool alt = e.KeyModifiers.HasFlag(KeyModifiers.Alt);
        bool ctrl = e.KeyModifiers.HasFlag(KeyModifiers.Control);

        if (e.Key == Key.Escape || (ctrl && e.Key == Key.W))
        {
            CloseRequested?.Invoke(this, EventArgs.Empty);
            e.Handled = true;
            return;
        }

        if (alt && e.Key == Key.Left)
        {
            vm.CycleSortLeft();
            e.Handled = true;
            return;
        }

        if (alt && e.Key == Key.Right)
        {
            vm.CycleSortRight();
            e.Handled = true;
            return;
        }

        switch (e.Key)
        {
            case Key.Up:
                vm.MoveSelectionUp();
                if (vm.SelectedProcess is not null) ProcessListBox.ScrollIntoView(vm.SelectedProcess);
                e.Handled = true;
                break;

            case Key.Down:
                vm.MoveSelectionDown();
                if (vm.SelectedProcess is not null) ProcessListBox.ScrollIntoView(vm.SelectedProcess);
                e.Handled = true;
                break;

            case Key.Enter:
                if (vm.SelectedProcess is not null)
                {
                    ProcessSelected?.Invoke(this, vm.SelectedProcess.Pid);
                    e.Handled = true;
                }
                break;
        }
    }

    private void OnProcessListPointerReleased(object? sender, PointerReleasedEventArgs e)
    {
        if (e.InitialPressMouseButton == MouseButton.Left &&
            DataContext is ProcessPickerViewModel { SelectedProcess: { } row })
        {
            ProcessSelected?.Invoke(this, row.Pid);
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
