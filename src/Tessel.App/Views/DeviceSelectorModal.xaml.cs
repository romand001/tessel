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
    public event EventHandler? ConfirmDeployRequested;
    public event EventHandler? CancelDeployRequested;
    public event EventHandler<string>? ForgetDeviceRequested;
    public event EventHandler<string>? RepairDeviceRequested;
    public event EventHandler<string>? UpdateDeviceRequested;
    public event EventHandler? ScanLanRequested;
    public event EventHandler? CloseRequested;

    public void FocusInput()
    {
        if (DataContext is DeviceSelectorViewModel vm)
        {
            if (vm.IsPairingMode)
            {
                TokenTextBox.Focus();
                Keyboard.Focus(TokenTextBox);
                return;
            }
            if (vm.IsDeployMode)
            {
                DeployUserTextBox.Focus();
                Keyboard.Focus(DeployUserTextBox);
                return;
            }
        }

        SearchTextBox.Focus();
        Keyboard.Focus(SearchTextBox);
        SearchTextBox.SelectAll();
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

        if (vm.IsDeployMode)
        {
            if (actualKey == Key.Enter && !vm.IsDeploying)
            {
                ConfirmDeployRequested?.Invoke(this, EventArgs.Empty);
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

            case Key.Delete:
                if (vm.SelectedItem is { IsSavedRemote: true } selectedSaved && string.IsNullOrEmpty(vm.SearchQuery))
                {
                    if (vm.RequestOrConfirmForget(selectedSaved.DeviceId))
                    {
                        ForgetDeviceRequested?.Invoke(this, selectedSaved.DeviceId);
                    }
                    e.Handled = true;
                }
                break;
        }
    }

    private void OnDeviceRowMouseUp(object sender, MouseButtonEventArgs e)
    {
        // Ignore clicks originating from inline row action buttons (Update / Re-pair / Forget)
        DependencyObject? src = e.OriginalSource as DependencyObject;
        while (src is not null && src != sender)
        {
            if (src is Button) return;
            src = System.Windows.Media.VisualTreeHelper.GetParent(src);
        }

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

    private void OnRowUpdateClick(object sender, RoutedEventArgs e)
    {
        e.Handled = true;
        if (sender is Button { Tag: DeviceSelectorItemViewModel item })
        {
            UpdateDeviceRequested?.Invoke(this, item.DeviceId);
        }
    }

    private void OnRowRepairClick(object sender, RoutedEventArgs e)
    {
        e.Handled = true;
        if (sender is Button { Tag: DeviceSelectorItemViewModel item })
        {
            RepairDeviceRequested?.Invoke(this, item.DeviceId);
        }
    }

    private void OnRowForgetClick(object sender, RoutedEventArgs e)
    {
        e.Handled = true;
        if (sender is Button { Tag: DeviceSelectorItemViewModel item } &&
            DataContext is DeviceSelectorViewModel vm &&
            vm.RequestOrConfirmForget(item.DeviceId))
        {
            ForgetDeviceRequested?.Invoke(this, item.DeviceId);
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

    private void OnConfirmDeployClick(object sender, RoutedEventArgs e)
    {
        ConfirmDeployRequested?.Invoke(this, EventArgs.Empty);
    }

    private void OnScanLanClick(object sender, RoutedEventArgs e)
    {
        e.Handled = true;
        ScanLanRequested?.Invoke(this, EventArgs.Empty);
        FocusInput();
    }

    private void OnCancelDeployClick(object sender, RoutedEventArgs e)
    {
        if (CancelDeployRequested is not null)
        {
            CancelDeployRequested.Invoke(this, EventArgs.Empty);
            FocusInput();
            return;
        }

        if (DataContext is DeviceSelectorViewModel vm)
        {
            vm.CancelDeployStep();
            FocusInput();
        }
    }

    private void OnCopyOneLinerClick(object sender, RoutedEventArgs e)
    {
        if (DataContext is DeviceSelectorViewModel vm)
        {
            try
            {
                Clipboard.SetText(vm.DeployCopyableOneLiner);
                vm.DeployStatusMessage = "Copied install/update one-liner to clipboard.";
            }
            catch
            {
                vm.DeployStatusMessage = vm.DeployCopyableOneLiner;
            }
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
