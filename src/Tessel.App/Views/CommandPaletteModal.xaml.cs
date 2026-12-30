using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using Tessel.App.ViewModels;

namespace Tessel.App.Views;

/// <summary>
/// VS Code-style fuzzy-searchable Command Palette overlay (Ctrl+Shift+P).
/// </summary>
public partial class CommandPaletteModal : UserControl
{
    public CommandPaletteModal()
    {
        InitializeComponent();
    }

    public event EventHandler<string>? CommandActivated;
    public event EventHandler? CloseRequested;

    public void FocusSearchInput()
    {
        Dispatcher.BeginInvoke(() =>
        {
            SearchInput.Focus();
            Keyboard.Focus(SearchInput);
            SearchInput.SelectAll();
        });
    }

    private void OnModalPreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (DataContext is not CommandPaletteViewModel vm) return;

        if (e.Key == Key.Escape)
        {
            e.Handled = true;
            CloseRequested?.Invoke(this, EventArgs.Empty);
            return;
        }

        if (e.Key == Key.Down)
        {
            e.Handled = true;
            vm.MoveSelection(1);
            if (vm.SelectedItem is not null) CommandsList.ScrollIntoView(vm.SelectedItem);
            return;
        }

        if (e.Key == Key.Up)
        {
            e.Handled = true;
            vm.MoveSelection(-1);
            if (vm.SelectedItem is not null) CommandsList.ScrollIntoView(vm.SelectedItem);
            return;
        }

        if (e.Key == Key.Enter && vm.SelectedItem is not null)
        {
            e.Handled = true;
            CommandActivated?.Invoke(this, vm.SelectedItem.Id);
        }
    }

    private void OnCommandDoubleClick(object sender, MouseButtonEventArgs e)
    {
        if (DataContext is CommandPaletteViewModel vm && vm.SelectedItem is not null)
        {
            CommandActivated?.Invoke(this, vm.SelectedItem.Id);
        }
    }

    private void OnCommandItemMouseUp(object sender, MouseButtonEventArgs e)
    {
        if (e.OriginalSource is DependencyObject dep)
        {
            var item = ItemsControl.ContainerFromElement(CommandsList, dep) as ListBoxItem;
            if (item?.DataContext is CommandPaletteItemViewModel cmd)
            {
                CommandActivated?.Invoke(this, cmd.Id);
            }
        }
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
