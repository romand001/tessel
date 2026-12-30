using System.Windows;
using System.Windows.Controls;
using Tessel.App.ViewModels;
using Tessel.App.Views;
using Tessel.Core;
using Xunit;

namespace Tessel.App.Tests;

/// <summary>
/// ViewModel and STA WPF tests verifying layered discovery UX in the Ctrl+N Device Selector:
/// auto fast-refresh on open, explicit Scan LAN trigger, SSH config username/port pre-fill and reset,
/// alias search and suppression, bare-alias / user@host[:port] manual SSH install, and modal rendering.
/// </summary>
public sealed class NetworkDiscoveryViewModelTests
{
    private sealed class RecordingDiscoveryService : IDeviceDiscoveryService
    {
        private List<DiscoveredAgent> _agents = new();
        private List<DiscoveredLanHost> _lanHosts = new();
        private bool _isScanning;
        private string? _scanStatus;

        public List<bool> RefreshCalls { get; } = new();
        public IReadOnlyList<DiscoveredAgent> DiscoveredAgents => _agents;
        public IReadOnlyList<DiscoveredLanHost> DiscoveredLanHosts => _lanHosts;
        public bool IsScanning => _isScanning;
        public string? ScanStatusText => _scanStatus;

        public event EventHandler? DiscoveredAgentsChanged;

        public void SetHosts(params DiscoveredLanHost[] hosts)
        {
            _lanHosts = [.. hosts];
            DiscoveredAgentsChanged?.Invoke(this, EventArgs.Empty);
        }

        public void SetAgents(params DiscoveredAgent[] agents)
        {
            _agents = [.. agents];
            DiscoveredAgentsChanged?.Invoke(this, EventArgs.Empty);
        }

        public Task RefreshDiscoveryAsync(bool fullSubnetScan = false, CancellationToken ct = default)
        {
            RefreshCalls.Add(fullSubnetScan);
            _isScanning = true;
            _scanStatus = fullSubnetScan ? "Scanning local network..." : "Checking nearby devices...";
            DiscoveredAgentsChanged?.Invoke(this, EventArgs.Empty);

            if (fullSubnetScan)
            {
                _lanHosts =
                [
                    .. _lanHosts,
                    new DiscoveredLanHost("192.168.2.225", "192.168.2.225", 22, "LINUX", SshUsername: null, Source: "LAN")
                ];
            }

            _isScanning = false;
            _scanStatus = null;
            DiscoveredAgentsChanged?.Invoke(this, EventArgs.Empty);
            return Task.CompletedTask;
        }

        public void Start() { }
        public void Stop() { }
        public void Dispose() { }
    }

    [Fact]
    public Task DeviceSelector_AutoRefreshesOnOpen_PrefillsAndResetsSshUser_SupportsAliasesAndScanLan()
    {
        return StaTestHelper.RunAsync(async () =>
        {
            var settings = new InMemorySettingsStore(new AppSettings { WindowWidth = 1200, WindowHeight = 800 });
            var creds = new InMemoryCredentialStore();
            var discovery = new RecordingDiscoveryService();
            var localProc = new FakeProcessTelemetryProvider();

            discovery.SetHosts(
                new DiscoveredLanHost("pve", "192.168.2.50", 2222, "LINUX", SshUsername: "root", Source: "SSH Config • LAN", Aliases: ["pve", "proxmox", "192.168.2.50"]),
                new DiscoveredLanHost("compute.local", "192.168.2.228", 22, "LINUX", SshUsername: null, Source: "LAN", Aliases: ["compute.local", "voice-gpu"]));

            using var localDash = new DashboardViewModel(new FakeTelemetryProvider(), localProc, settings, autoStartPolling: false);
            using var workspace = new WorkspaceViewModel(
                localDash, localProc, settings, creds, discovery, new DefaultRemoteAgentClientFactory(),
                ownsLocalDashboard: false, startDiscovery: false, restoreSavedLayout: false,
                dispatchToUi: action => action());

            // 1. Opening Ctrl+N automatically triggers a fast (non-subnet) discovery refresh
            workspace.OpenDeviceSelector();
            await Task.Delay(30);
            Assert.Contains(false, discovery.RefreshCalls);
            Assert.DoesNotContain(true, discovery.RefreshCalls);

            // 2. Searching by SSH config alias ("proxmox") finds pve and pre-fills root + port 2222
            workspace.DeviceSelector.SearchQuery = "proxmox";
            DeviceSelectorItemViewModel pveRow = Assert.Single(workspace.DeviceSelector.FilteredItems, i => i.Kind == DeviceSelectorEntryKind.DiscoveredLanSsh);
            Assert.Equal("pve", pveRow.DisplayName);
            Assert.Contains("root@192.168.2.50:2222", pveRow.Subtitle);
            Assert.Contains("SSH Config • LAN", pveRow.Subtitle);

            await workspace.ActivateDeviceSelectorItemAsync(pveRow);
            Assert.True(workspace.DeviceSelector.IsDeployMode);
            Assert.Equal("192.168.2.50", workspace.DeviceSelector.DeployHost);
            Assert.Equal("root", workspace.DeviceSelector.DeployUsername);
            Assert.Equal("2222", workspace.DeviceSelector.DeploySshPortText);

            // 3. Cancelling and opening deploy for another host with no SshUsername resets DeployUsername cleanly
            workspace.DeviceSelector.CancelDeployStep();
            workspace.DeviceSelector.SearchQuery = "voice-gpu";
            DeviceSelectorItemViewModel computeRow = Assert.Single(workspace.DeviceSelector.FilteredItems, i => i.Kind == DeviceSelectorEntryKind.DiscoveredLanSsh);
            await workspace.ActivateDeviceSelectorItemAsync(computeRow);
            Assert.Equal("192.168.2.228", workspace.DeviceSelector.DeployHost);
            Assert.Equal(Environment.UserName, workspace.DeviceSelector.DeployUsername);
            Assert.Equal("22", workspace.DeviceSelector.DeploySshPortText);
            workspace.DeviceSelector.CancelDeployStep();

            // 4. Bare alias ("homelab") and user@host:port ("admin@nas:2200") offer manual SSH install without breaking TryParseEndpoint
            Assert.False(RemoteEndpointHelpers.TryParseEndpoint("homelab", out _, out _));
            workspace.DeviceSelector.SearchQuery = "homelab";
            DeviceSelectorItemViewModel bareManual = Assert.Single(workspace.DeviceSelector.FilteredItems, i => i.Kind == DeviceSelectorEntryKind.ManualSshInstall);
            Assert.Equal("homelab", bareManual.Host);
            Assert.Equal(22, bareManual.SshPort);

            workspace.DeviceSelector.SearchQuery = "admin@nas:2200";
            DeviceSelectorItemViewModel userPortManual = Assert.Single(workspace.DeviceSelector.FilteredItems, i => i.Kind == DeviceSelectorEntryKind.ManualSshInstall);
            await workspace.ActivateDeviceSelectorItemAsync(userPortManual);
            Assert.Equal("nas", workspace.DeviceSelector.DeployHost);
            Assert.Equal("admin", workspace.DeviceSelector.DeployUsername);
            Assert.Equal("2200", workspace.DeviceSelector.DeploySshPortText);
            workspace.DeviceSelector.CancelDeployStep();

            // 5. Explicit Scan LAN triggers fullSubnetScan=true and surfaces newly probed hosts
            workspace.DeviceSelector.SearchQuery = string.Empty;
            await workspace.ScanLanAsync();
            Assert.Contains(true, discovery.RefreshCalls);
            Assert.Contains(workspace.DeviceSelector.FilteredItems, i => i.Host == "192.168.2.225" && i.Kind == DeviceSelectorEntryKind.DiscoveredLanSsh);

            // 6. Alias-aware suppression hides redundant INSTALL rows once a host is discovered as a Tessel agent
            discovery.SetAgents(new DiscoveredAgent("pve-agent", "proxmox", "10.99.0.50", 7483, "linux", "AABBCCDDEEFF0011"));
            Assert.DoesNotContain(workspace.DeviceSelector.FilteredItems, i => i.Kind == DeviceSelectorEntryKind.DiscoveredLanSsh && i.DisplayName == "pve");
        });
    }

    [Fact]
    public Task DeviceSelectorModal_RendersScanLanButtonAndStatusCleanly()
    {
        return StaTestHelper.RunAsync(() =>
        {
            var vm = new DeviceSelectorViewModel();
            vm.UpdateInventory(
                Array.Empty<SavedRemoteDevice>(),
                Array.Empty<DiscoveredAgent>(),
                [PaneWorkspaceEngine.LocalDeviceId],
                [PaneWorkspaceEngine.LocalDeviceId],
                discoveredLanHosts: [new DiscoveredLanHost("pve", "192.168.2.50", 22, "LINUX", "root", "SSH Config • LAN")],
                isScanning: true,
                scanStatusText: "Scanning local network...");

            var modal = new DeviceSelectorModal { DataContext = vm };
            var window = new Window
            {
                Width = 900,
                Height = 640,
                Content = modal,
                ShowActivated = false,
                ShowInTaskbar = false
            };
            window.Resources.MergedDictionaries.Add(new ResourceDictionary
            {
                Source = new Uri("pack://application:,,,/Tessel;component/Themes/ObsidianTheme.xaml", UriKind.Absolute)
            });

            try
            {
                window.Show();
                window.UpdateLayout();
                StaTestHelper.FlushDispatcher();

                Button? scanBtn = modal.FindName("ScanLanButton") as Button;
                Assert.NotNull(scanBtn);
                Assert.Equal("Scanning...", scanBtn!.Content);
                Assert.False(scanBtn.IsEnabled);
                Assert.False(scanBtn.Focusable);
                Assert.True(vm.HasScanStatus);
                Assert.Equal("Scanning local network...", vm.ScanStatusText);
            }
            finally
            {
                window.Close();
            }

            return Task.CompletedTask;
        });
    }
}
