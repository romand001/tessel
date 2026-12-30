using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Tessel.App.ViewModels;

namespace Tessel.Linux.App.Views;

/// <summary>
/// Searchable Ctrl+N Device Selector, inline TLS 1.3 TOFU pairing, and SSH agent deploy modal overlay.
/// </summary>
public partial class DeviceSelectorModal : UserControl
{
    public DeviceSelectorModal()
    {
        InitializeComponent();
        AddHandler(KeyDownEvent, OnModalTunnelKeyDown, RoutingStrategies.Tunnel);
        DeviceListBox.PointerReleased += OnDeviceListPointerReleased;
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
        Dispatcher.UIThread.Post(() =>
        {
            if (DataContext is DeviceSelectorViewModel vm)
            {
                if (vm.IsPairingMode)
                {
                    TokenTextBox.Focus();
                    return;
                }

                if (vm.IsDeployMode)
                {
                    DeployUserTextBox.Focus();
                    return;
                }
            }

            SearchTextBox.Focus();
            SearchTextBox.SelectAll();
        }, DispatcherPriority.Input);
    }

    private void OnModalTunnelKeyDown(object? sender, KeyEventArgs e)
    {
        if (DataContext is not DeviceSelectorViewModel vm) return;

        bool ctrl = e.KeyModifiers.HasFlag(KeyModifiers.Control);
        bool shift = e.KeyModifiers.HasFlag(KeyModifiers.Shift);

        if (e.Key == Key.Escape || (ctrl && e.Key == Key.W))
        {
            CloseRequested?.Invoke(this, EventArgs.Empty);
            e.Handled = true;
            return;
        }

        if (vm.IsPairingMode)
        {
            if (e.Key == Key.Enter)
            {
                ConfirmPairingRequested?.Invoke(this, EventArgs.Empty);
                e.Handled = true;
            }
            return;
        }

        if (vm.IsDeployMode)
        {
            if (e.Key == Key.Enter && !vm.IsDeploying)
            {
                ConfirmDeployRequested?.Invoke(this, EventArgs.Empty);
                e.Handled = true;
            }
            return;
        }

        switch (e.Key)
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
                    ItemActivated?.Invoke(this, (vm.SelectedItem, shift));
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

    private void OnDeviceListPointerReleased(object? sender, PointerReleasedEventArgs e)
    {
        if (e.InitialPressMouseButton != MouseButton.Left) return;

        // Ignore clicks on inline Update / Re-pair / Forget action buttons
        Visual? src = e.Source as Visual;
        while (src is not null && src != DeviceListBox)
        {
            if (src is Button) return;
            src = src.GetVisualParent();
        }

        if (DataContext is DeviceSelectorViewModel { SelectedItem: { } item })
        {
            bool invertAxis = e.KeyModifiers.HasFlag(KeyModifiers.Shift);
            ItemActivated?.Invoke(this, (item, invertAxis));
            e.Handled = true;
        }
    }

    private void OnRowUpdateClick(object? sender, RoutedEventArgs e)
    {
        e.Handled = true;
        if (sender is Button { Tag: DeviceSelectorItemViewModel item })
        {
            UpdateDeviceRequested?.Invoke(this, item.DeviceId);
        }
    }

    private void OnRowRepairClick(object? sender, RoutedEventArgs e)
    {
        e.Handled = true;
        if (sender is Button { Tag: DeviceSelectorItemViewModel item })
        {
            RepairDeviceRequested?.Invoke(this, item.DeviceId);
        }
    }

    private void OnRowForgetClick(object? sender, RoutedEventArgs e)
    {
        e.Handled = true;
        if (sender is Button { Tag: DeviceSelectorItemViewModel item } &&
            DataContext is DeviceSelectorViewModel vm &&
            vm.RequestOrConfirmForget(item.DeviceId))
        {
            ForgetDeviceRequested?.Invoke(this, item.DeviceId);
        }
    }

    private void OnConfirmPairingClick(object? sender, RoutedEventArgs e) =>
        ConfirmPairingRequested?.Invoke(this, EventArgs.Empty);

    private void OnCancelPairingClick(object? sender, RoutedEventArgs e)
    {
        if (DataContext is DeviceSelectorViewModel vm)
        {
            vm.CancelPairingStep();
            FocusInput();
        }
    }

    private void OnConfirmDeployClick(object? sender, RoutedEventArgs e) =>
        ConfirmDeployRequested?.Invoke(this, EventArgs.Empty);

    private void OnScanLanClick(object? sender, RoutedEventArgs e)
    {
        e.Handled = true;
        ScanLanRequested?.Invoke(this, EventArgs.Empty);
        FocusInput();
    }

    private void OnCancelDeployClick(object? sender, RoutedEventArgs e)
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

    private async void OnCopyOneLinerClick(object? sender, RoutedEventArgs e)
    {
        if (DataContext is not DeviceSelectorViewModel vm) return;

        try
        {
            TopLevel? top = TopLevel.GetTopLevel(this);
            if (top?.Clipboard is { } clipboard)
            {
                await clipboard.SetTextAsync(vm.DeployCopyableOneLiner);
                vm.DeployStatusMessage = "Copied install/update one-liner to clipboard.";
                return;
            }
        }
        catch
        {
            // Fall through to inline status display
        }

        vm.DeployStatusMessage = vm.DeployCopyableOneLiner;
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
