using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using Tessel.App.ViewModels;

namespace Tessel.App.Views;

/// <summary>
/// Searchable, keyboard-first Process Picker modal overlay (Ctrl+P).
/// </summary>
public partial class ProcessPickerModal : UserControl
{
    public ProcessPickerModal()
    {
        InitializeComponent();
        IsVisibleChanged += OnIsVisibleChanged;
    }

    public event EventHandler<int>? ProcessSelected;
    public event EventHandler? CloseRequested;

    /// <summary>
    /// Focuses and selects the search input box immediately.
    /// </summary>
    public void FocusSearchInput()
    {
        SearchTextBox.Focus();
        Keyboard.Focus(SearchTextBox);
        SearchTextBox.SelectAll();
    }

    private void OnIsVisibleChanged(object sender, DependencyPropertyChangedEventArgs e)
    {
        if (e.NewValue is true)
        {
            Dispatcher.BeginInvoke(FocusSearchInput, System.Windows.Threading.DispatcherPriority.Input);
        }
    }

    private void OnModalPreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (DataContext is not ProcessPickerViewModel vm)
        {
            return;
        }

        Key actualKey = e.Key == Key.System ? e.SystemKey : e.Key;
        ModifierKeys modifiers = Keyboard.Modifiers;

        if (modifiers.HasFlag(ModifierKeys.Alt))
        {
            if (actualKey == Key.Left)
            {
                vm.CycleSortLeft();
                e.Handled = true;
                return;
            }

            if (actualKey == Key.Right)
            {
                vm.CycleSortRight();
                e.Handled = true;
                return;
            }
        }

        switch (actualKey)
        {
            case Key.Up:
                vm.MoveSelectionUp();
                ScrollSelectedIntoView(vm.SelectedProcess);
                e.Handled = true;
                break;

            case Key.Down:
                vm.MoveSelectionDown();
                ScrollSelectedIntoView(vm.SelectedProcess);
                e.Handled = true;
                break;

            case Key.Enter:
                if (vm.SelectedPid is int pid)
                {
                    ProcessSelected?.Invoke(this, pid);
                    e.Handled = true;
                }
                break;

            case Key.Escape:
                CloseRequested?.Invoke(this, EventArgs.Empty);
                e.Handled = true;
                break;

            case Key.W when modifiers.HasFlag(ModifierKeys.Control):
                CloseRequested?.Invoke(this, EventArgs.Empty);
                e.Handled = true;
                break;
        }
    }

    private void ScrollSelectedIntoView(ProcessRowViewModel? item)
    {
        if (item is not null)
        {
            ProcessListBox.ScrollIntoView(item);
        }
    }

    private void OnProcessRowMouseUp(object sender, MouseButtonEventArgs e)
    {
        if (sender is ListBoxItem item && item.DataContext is ProcessRowViewModel row)
        {
            if (DataContext is ProcessPickerViewModel vm)
            {
                vm.SelectedProcess = row;
            }

            ProcessSelected?.Invoke(this, row.Pid);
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
