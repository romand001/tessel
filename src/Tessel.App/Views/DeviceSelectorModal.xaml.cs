using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using Tessel.App.ViewModels;

namespace Tessel.App.Views;

/// <summary>
/// Searchable Ctrl+N Device Selector and inline TLS 1.3 TOFU pairing modal overlay.
/// </summary>
public partial class DeviceSelectorModal : UserControl
{
    public DeviceSelectorModal()
    {
        InitializeComponent();
        IsVisibleChanged += OnIsVisibleChanged;
    }

    public event EventHandler<(DeviceSelectorItemViewModel Item, bool InvertAxis)>? ItemActivated;
    public event EventHandler? ConfirmPairingRequested;
    public event EventHandler? CloseRequested;

    public void FocusInput()
    {
        if (DataContext is DeviceSelectorViewModel vm && vm.IsPairingMode)
        {
            TokenTextBox.Focus();
            Keyboard.Focus(TokenTextBox);
        }
        else
        {
            SearchTextBox.Focus();
            Keyboard.Focus(SearchTextBox);
            SearchTextBox.SelectAll();
        }
    }

    private void OnIsVisibleChanged(object sender, DependencyPropertyChangedEventArgs e)
    {
        if (e.NewValue is true)
        {
            Dispatcher.BeginInvoke(FocusInput, System.Windows.Threading.DispatcherPriority.Input);
        }
    }

    private void OnModalPreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (DataContext is not DeviceSelectorViewModel vm)
        {
            return;
        }

        Key actualKey = e.Key == Key.System ? e.SystemKey : e.Key;
        ModifierKeys modifiers = Keyboard.Modifiers;

        if (actualKey == Key.Escape || (modifiers.HasFlag(ModifierKeys.Control) && actualKey == Key.W))
        {
            CloseRequested?.Invoke(this, EventArgs.Empty);
            e.Handled = true;
            return;
        }

        if (vm.IsPairingMode)
        {
            if (actualKey == Key.Enter)
            {
                ConfirmPairingRequested?.Invoke(this, EventArgs.Empty);
                e.Handled = true;
            }
            return;
        }

        switch (actualKey)
        {
            case Key.Up:
                vm.MoveSelectionUp();
                if (vm.SelectedItem is not null) DeviceListBox.ScrollIntoView(vm.SelectedItem);
                e.Handled = true;
                break;

            case Key.Down:
                vm.MoveSelectionDown();
                if (vm.SelectedItem is not null) DeviceListBox.ScrollIntoView(vm.SelectedItem);
                e.Handled = true;
                break;

            case Key.Enter:
                if (vm.SelectedItem is not null)
                {
                    bool invertAxis = modifiers.HasFlag(ModifierKeys.Shift);
                    ItemActivated?.Invoke(this, (vm.SelectedItem, invertAxis));
                    e.Handled = true;
                }
                break;
        }
    }

    private void OnDeviceRowMouseUp(object sender, MouseButtonEventArgs e)
    {
        if (sender is ListBoxItem lbi && lbi.DataContext is DeviceSelectorItemViewModel item)
        {
            if (DataContext is DeviceSelectorViewModel vm)
            {
                vm.SelectedItem = item;
            }
            bool invertAxis = Keyboard.Modifiers.HasFlag(ModifierKeys.Shift);
            ItemActivated?.Invoke(this, (item, invertAxis));
            e.Handled = true;
        }
    }

    private void OnConfirmPairingClick(object sender, RoutedEventArgs e)
    {
        ConfirmPairingRequested?.Invoke(this, EventArgs.Empty);
    }

    private void OnCancelPairingClick(object sender, RoutedEventArgs e)
    {
        if (DataContext is DeviceSelectorViewModel vm)
        {
            vm.CancelPairingStep();
            FocusInput();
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
