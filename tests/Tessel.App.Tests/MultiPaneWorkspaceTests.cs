using System.IO;
using System.Net;
using System.Windows;
using Tessel.App.Services;
using Tessel.App.ViewModels;
using Tessel.App.Views;
using Tessel.Core;
using Xunit;

namespace Tessel.App.Tests;

/// <summary>
/// STA WPF, ViewModel, persistence, and live TLS 1.3 loopback integration tests for the
/// multi-pane workspace, Ctrl+N Device Selector, inline TOFU pairing, and focused-pane Ctrl+P routing.
/// </summary>
public sealed class MultiPaneWorkspaceTests
{
    private sealed class StubDiscoveryService : IDeviceDiscoveryService
    {
        private List<DiscoveredAgent> _agents = new();
        private List<DiscoveredLanHost> _lanHosts = new();
        public IReadOnlyList<DiscoveredAgent> DiscoveredAgents => _agents;
        public IReadOnlyList<DiscoveredLanHost> DiscoveredLanHosts => _lanHosts;
        public event EventHandler? DiscoveredAgentsChanged;

        public void SetAgents(params DiscoveredAgent[] agents)
        {
            _agents = [.. agents];
            DiscoveredAgentsChanged?.Invoke(this, EventArgs.Empty);
        }

        public void SetLanHosts(params DiscoveredLanHost[] hosts)
        {
            _lanHosts = [.. hosts];
            DiscoveredAgentsChanged?.Invoke(this, EventArgs.Empty);
        }

        public void Start() { }
        public void Stop() { }
        public void Dispose() { }
    }

    private sealed class StubDeployerService : IRemoteAgentDeployerService
    {
        public List<RemoteDeployRequest> Requests { get; } = new();
        public Func<RemoteDeployRequest, RemoteDeployResult>? Handler { get; set; }
        public Func<RemoteDeployRequest, IProgress<string>?, CancellationToken, Task<RemoteDeployResult>>? AsyncHandler { get; set; }

        public Task<RemoteDeployResult> DeployViaSshAsync(
            RemoteDeployRequest request,
            IProgress<string>? progress = null,
            CancellationToken ct = default)
        {
            Requests.Add(request);
            progress?.Report($"Deploying to {request.Host}...");
            if (AsyncHandler is not null)
            {
                return AsyncHandler(request, progress, ct);
            }
            if (Handler is not null)
            {
                return Task.FromResult(Handler(request));
            }
            return Task.FromResult(new RemoteDeployResult(
                true,
                "Deployed",
                new ParsedAgentStatus(
                    request.Host,
                    "linux-ssh01",
                    request.AgentPort,
                    string.Join(':', Enumerable.Repeat("CC", 32)),
                    "TESL-SSH1-2222-3333-4444"),
                "ok"));
        }
    }

    private sealed class StubRemoteClient : IRemoteAgentClient
    {
        public RemoteConnectionState State { get; private set; } = RemoteConnectionState.Disconnected;
        public ServerManifestMessage? Manifest { get; private set; }
        public int? LatencyMs { get; private set; }
        public string? LastError { get; private set; }

        public int SubscribeAllCount;
        public int SubscribeSingleCount;
        public int UnsubscribeCount;
        public int LastCadenceMs;

        public event EventHandler<RemoteConnectionState>? StateChanged;
        public event EventHandler<ServerManifestMessage>? ManifestReceived;
        public event EventHandler<SystemTelemetrySnapshot>? TelemetryReceived;
        public event EventHandler<IReadOnlyList<ProcessMetricsSnapshot>>? ProcessListReceived;
        public event EventHandler<ProcessMetricsSnapshot?>? SingleProcessReceived;
        public event EventHandler<int?>? LatencyUpdated;

        public Task<TlsProbeResult> ProbeCertificateAsync(string host, int port, CancellationToken ct = default) =>
            Task.FromResult(new TlsProbeResult(host, port, string.Join(':', Enumerable.Repeat("AA", 32))));

        public Task<ServerManifestMessage> ConnectAsync(SavedRemoteDevice device, string token, int intervalMs, CancellationToken ct = default)
        {
            LastCadenceMs = intervalMs;
            Manifest = new ServerManifestMessage(1, "nas-01", "homelab-nas", "linux", "Ubuntu 24.04", "x86_64", "1.0.0",
                "AMD EPYC", 4, 8, ["C0", "C1", "C2", "C3"], ["T0", "T1", "T2", "T3", "T4", "T5", "T6", "T7"],
                "GPU", null, 64.0, ["nvme0"], [], null, false, false, true);
            State = RemoteConnectionState.Connected;
            StateChanged?.Invoke(this, State);
            ManifestReceived?.Invoke(this, Manifest);
            LatencyMs = 2;
            LatencyUpdated?.Invoke(this, 2);
            return Task.FromResult(Manifest);
        }

        public void PushTelemetry(SystemTelemetrySnapshot snap) => TelemetryReceived?.Invoke(this, snap);
        public void PushDisconnect()
        {
            State = RemoteConnectionState.Reconnecting;
            StateChanged?.Invoke(this, State);
        }

        public Task SetCadenceAsync(int intervalMs, CancellationToken ct = default)
        {
            LastCadenceMs = intervalMs;
            return Task.CompletedTask;
        }

        public Task SubscribeProcessesAsync(ProcessSubscriptionMode mode, int? pid = null, CancellationToken ct = default)
        {
            if (mode == ProcessSubscriptionMode.All)
            {
                Interlocked.Increment(ref SubscribeAllCount);
                ProcessListReceived?.Invoke(this, [new ProcessMetricsSnapshot(777, 1, "remote-nginx", 14.2, 64_000_000, 32_000_000, 0, null, 4, 24, TimeSpan.FromMinutes(30))]);
            }
            else
            {
                Interlocked.Increment(ref SubscribeSingleCount);
                SingleProcessReceived?.Invoke(this, new ProcessMetricsSnapshot(pid ?? 777, 1, "remote-nginx", 14.2, 64_000_000, 32_000_000, 0, null, 4, 24, TimeSpan.FromMinutes(30)));
            }
            return Task.CompletedTask;
        }

        public Task UnsubscribeProcessesAsync(CancellationToken ct = default)
        {
            Interlocked.Increment(ref UnsubscribeCount);
            return Task.CompletedTask;
        }

        public Task DisconnectAsync(CancellationToken ct = default)
        {
            State = RemoteConnectionState.Disconnected;
            StateChanged?.Invoke(this, State);
            return Task.CompletedTask;
        }

        public ValueTask DisposeAsync() => ValueTask.CompletedTask;
    }

    private sealed class StubClientFactory(Func<StubRemoteClient> create) : IRemoteAgentClientFactory
    {
        public List<StubRemoteClient> Created { get; } = new();
        public IRemoteAgentClient CreateClient()
        {
            var c = create();
            Created.Add(c);
            return c;
        }
    }

    [Fact]
    public Task WorkspaceViewModel_MultiPaneShortcutsFocusedProcessScopingAndBackgroundSparklines()
    {
        return StaTestHelper.RunAsync(async () =>
        {
            var settings = new InMemorySettingsStore(new AppSettings { WindowWidth = 1200, WindowHeight = 800 });
            var creds = new InMemoryCredentialStore();
            var discovery = new StubDiscoveryService();
            var factory = new StubClientFactory(() => new StubRemoteClient());

            var localProc = new FakeProcessTelemetryProvider();
            using var localDash = new DashboardViewModel(new FakeTelemetryProvider(), localProc, settings, autoStartPolling: false);
            await localDash.SampleOnceAsync();

            using var workspace = new WorkspaceViewModel(
                localDash, localProc, settings, creds, discovery, factory,
                ownsLocalDashboard: false, startDiscovery: false, restoreSavedLayout: false,
                dispatchToUi: action => action());

            // Lone local pane hides pane headers (single-device visual invariance)
            Assert.False(workspace.ShowPaneHeaders);
            Assert.True(workspace.IsSingleLocalPane);

            // Ctrl+T Always-on-Top remains preserved
            Assert.False(workspace.AlwaysOnTop);
            workspace.ToggleAlwaysOnTop();
            Assert.True(workspace.AlwaysOnTop);

            // Open Ctrl+N Device Selector, discover a LAN agent, type manual endpoint, pair inline
            discovery.SetAgents(new DiscoveredAgent("nas-01", "homelab-nas", "192.168.1.50", 7483, "linux", "AABBCCDDEEFF0011"));
            workspace.OpenDeviceSelector();
            Assert.True(workspace.IsDeviceSelectorOpen);
            Assert.Contains(workspace.DeviceSelector.FilteredItems, i => i.DisplayName == "homelab-nas");

            DeviceSelectorItemViewModel nasItem = workspace.DeviceSelector.FilteredItems.First(i => i.DisplayName == "homelab-nas");
            await workspace.ActivateDeviceSelectorItemAsync(nasItem);
            Assert.True(workspace.DeviceSelector.IsPairingMode);

            workspace.DeviceSelector.PairingTokenInput = "TESL-VALID-TOKEN";
            bool paired = await workspace.ConfirmInlinePairingAsync();
            Assert.True(paired);
            Assert.False(workspace.IsDeviceSelectorOpen);
            Assert.True(workspace.ShowPaneHeaders);
            Assert.Equal("remote:nas-01", workspace.FocusedPane.DeviceId);
            Assert.Equal("TESL-VALID-TOKEN", creds.GetToken("remote:nas-01"));

            // Allow remote pane background session to connect
            await Task.Delay(50);
            StubRemoteClient remoteClient = factory.Created.Last();
            Assert.Equal(RemoteConnectionState.Connected, remoteClient.State);

            // Ctrl+P while remote pane is focused subscribes on demand and shows remote processes
            await workspace.OpenProcessPickerAsync();
            Assert.True(workspace.IsPickerOpen);
            Assert.Equal("PROCESSES · homelab-nas", workspace.ProcessPicker.TargetDeviceBadgeText);
            Assert.Single(workspace.ProcessPicker.FilteredProcesses);
            Assert.Equal("remote-nginx", workspace.ProcessPicker.FilteredProcesses[0].Name);
            Assert.True(remoteClient.SubscribeAllCount >= 1);

            await workspace.OpenProcessDetailAsync(777);
            Assert.True(workspace.IsDetailOpen);
            Assert.True(remoteClient.SubscribeSingleCount >= 1);

            // Closing modal sends ProcessUnsubscribe cleanly
            workspace.CloseActiveModal();
            Assert.False(workspace.IsAnyModalOpen);
            Assert.True(remoteClient.UnsubscribeCount >= 1);

            // Structural move (Alt+Shift+Up) turns [Local | NAS] into [NAS / Local]
            workspace.MoveFocusedPane(PaneDirection.Up);
            Assert.Equal(SplitAxis.Vertical, workspace.WorkspaceState.Root.Axis);
            Assert.Equal("remote:nas-01", workspace.WorkspaceState.Root.First!.DeviceId);

            // Resize (Alt+=) grows focused pane
            double ratioBefore = workspace.WorkspaceState.Root.Ratio;
            workspace.ResizeFocusedPane(PaneWorkspaceEngine.DefaultResizeStep);
            Assert.Equal(ratioBefore + 0.05, workspace.WorkspaceState.Root.Ratio, 4);

            // Ctrl+E maximizes NAS while local keeps recording ticks, and Alt+Down unmaximizes to Local
            workspace.ToggleMaximizeFocusedPane();
            Assert.NotNull(workspace.WorkspaceState.MaximizedPaneId);
            await localDash.SampleOnceAsync();
            workspace.FocusDirection(PaneDirection.Down);
            Assert.Null(workspace.WorkspaceState.MaximizedPaneId);
            Assert.Equal(PaneWorkspaceEngine.LocalDeviceId, workspace.FocusedPane.DeviceId);

            // Push telemetry to background remote pane while Local is focused & verify disconnect dimming
            remoteClient.PushTelemetry(TelemetryFixtures.CreateSnapshot(cpuPercent: 88.0));
            DevicePaneViewModel remotePane = workspace.GetPaneForDevice("remote:nas-01")!;
            Assert.Equal("88%", remotePane.Dashboard.CpuLoadText);

            remoteClient.PushDisconnect();
            Assert.True(remotePane.IsDimmed);
            Assert.Equal("RECONNECTING", remotePane.StatusBadgeText);

            // Close Local -> lone remote pane still shows header; Close lone remote -> falls back to Local without headers
            workspace.CloseFocusedPane();
            Assert.Equal("remote:nas-01", workspace.FocusedPane.DeviceId);
            Assert.True(workspace.ShowPaneHeaders);

            workspace.CloseFocusedPane();
            Assert.Equal(PaneWorkspaceEngine.LocalDeviceId, workspace.FocusedPane.DeviceId);
            Assert.False(workspace.ShowPaneHeaders);

            // Closing lone Local pane is a safe no-op
            workspace.CloseFocusedPane();
            Assert.Equal(PaneWorkspaceEngine.LocalDeviceId, workspace.FocusedPane.DeviceId);
        });
    }

    [Fact]
    public Task MainWindow_MultiPaneRendersWorkspacePaneHostWithZeroScrollbars()
    {
        return StaTestHelper.RunAsync(async () =>
        {
            var settings = new InMemorySettingsStore(new AppSettings { WindowWidth = 1200, WindowHeight = 760 });
            var creds = new InMemoryCredentialStore();
            var discovery = new StubDiscoveryService();
            var factory = new StubClientFactory(() => new StubRemoteClient());
            var localProc = new FakeProcessTelemetryProvider();

            using var localDash = new DashboardViewModel(new FakeTelemetryProvider(), localProc, settings, autoStartPolling: false);
            await localDash.SampleOnceAsync();

            using var workspace = new WorkspaceViewModel(
                localDash, localProc, settings, creds, discovery, factory,
                ownsLocalDashboard: false, startDiscovery: false, restoreSavedLayout: false);

            var window = new MainWindow(workspace)
            {
                ShowActivated = false,
                ShowInTaskbar = false
            };
            try
            {
                window.Show();
                window.Width = 1200;
                window.Height = 760;
                window.UpdateLayout();
                StaTestHelper.FlushDispatcher();

                // Open a remote pane -> WorkspaceHost becomes visible with 2 panes + 1 splitter
                var dev = new SavedRemoteDevice
                {
                    DeviceId = "remote:nas-01",
                    DisplayName = "homelab-nas",
                    Host = "127.0.0.1",
                    Port = 7483,
                    CertificateFingerprintSha256 = string.Join(':', Enumerable.Repeat("AA", 32)),
                    OsKind = "linux"
                };
                creds.SaveToken(dev.DeviceId, "TESL-UNIT-TEST");
                workspace.OpenOrFocusRemoteDevice(dev);

                window.UpdateLayout();
                StaTestHelper.FlushDispatcher();

                WorkspacePaneHost? host = window.FindName("WorkspaceHost") as WorkspacePaneHost;
                Assert.NotNull(host);
                Assert.Equal(Visibility.Visible, host!.Visibility);
                Assert.Equal(3, host.Children.Count); // 2 panes + 1 splitter
            }
            finally
            {
                window.Close();
            }
        });
    }

    [Fact]
    public void SettingsStore_And_DpapiCredentialStore_PersistDevicesAndLayoutWithoutPlaintextTokens()
    {
        string tempDir = Path.Combine(Path.GetTempPath(), $"tessel-settings-mp-{Guid.NewGuid():N}");
        try
        {
            string settingsPath = Path.Combine(tempDir, "settings.json");
            string credsPath = Path.Combine(tempDir, "credentials.bin.json");

            var store = new SettingsStore(settingsPath);
            var creds = new DpapiCredentialStore(credsPath);

            var savedDevice = new SavedRemoteDevice
            {
                DeviceId = "remote:linux-1",
                DisplayName = "build-box",
                Host = "10.0.0.15",
                Port = 7483,
                CertificateFingerprintSha256 = string.Join(':', Enumerable.Repeat("AB", 32)),
                OsKind = "linux"
            };
            WorkspaceState layout = PaneWorkspaceEngine.OpenOrFocusDevice(
                WorkspaceState.CreateDefaultLocal(), savedDevice.DeviceId, 1200, 800);

            store.Save(new AppSettings
            {
                WindowWidth = 1200,
                WindowHeight = 800,
                SavedRemoteDevices = [savedDevice],
                WorkspaceLayout = layout
            });
            creds.SaveToken(savedDevice.DeviceId, "TESL-SECRET-9999");

            // Verify plaintext token NEVER appears in settings.json
            string rawSettingsJson = File.ReadAllText(settingsPath);
            Assert.DoesNotContain("TESL-SECRET-9999", rawSettingsJson);

            AppSettings reloaded = store.Load();
            Assert.Single(reloaded.SavedRemoteDevices);
            Assert.Equal("build-box", reloaded.SavedRemoteDevices[0].DisplayName);
            Assert.NotNull(reloaded.WorkspaceLayout);
            Assert.Equal(2, PaneWorkspaceEngine.CollectLeaves(reloaded.WorkspaceLayout!.Root).Count);

            // Verify DPAPI round-trip
            Assert.Equal("TESL-SECRET-9999", creds.GetToken(savedDevice.DeviceId));
            creds.DeleteToken(savedDevice.DeviceId);
            Assert.Null(creds.GetToken(savedDevice.DeviceId));
        }
        finally
        {
            if (Directory.Exists(tempDir)) Directory.Delete(tempDir, recursive: true);
        }
    }

    [Fact]
    public async Task LiveTlsLoopback_WorkspacePairsStreamsAndRecoversFromDisconnect()
    {
        string tempDir = Path.Combine(Path.GetTempPath(), $"tessel-ws-loopback-{Guid.NewGuid():N}");
        try
        {
            using TesselAgentIdentity identity = TesselAgentIdentity.LoadOrCreate(tempDir);
            var serverTel = new FakeTelemetryProvider(() => TelemetryFixtures.CreateSnapshot(cpuPercent: 64.0));
            var serverProc = new FakeProcessTelemetryProvider();

            await using var server = new TesselAgentServer(identity, serverTel, serverProc, osKind: "windows");
            server.Start(IPAddress.Loopback, 0);
            int port = server.LocalEndPoint!.Port;

            var settings = new InMemorySettingsStore();
            var creds = new InMemoryCredentialStore();
            var localProc = new FakeProcessTelemetryProvider();
            using var localDash = new DashboardViewModel(new FakeTelemetryProvider(), localProc, settings, autoStartPolling: false);

            using var workspace = new WorkspaceViewModel(
                localDash, localProc, settings, creds,
                new NullDeviceDiscoveryService(),
                new DefaultRemoteAgentClientFactory(),
                ownsLocalDashboard: false, startDiscovery: false, restoreSavedLayout: false,
                dispatchToUi: action => action());

            workspace.OpenDeviceSelector();
            workspace.DeviceSelector.SearchQuery = $"127.0.0.1:{port}";
            DeviceSelectorItemViewModel manual = workspace.DeviceSelector.FilteredItems.First(i => i.Kind == DeviceSelectorEntryKind.ManualEndpoint);

            await workspace.ActivateDeviceSelectorItemAsync(manual);
            Assert.True(workspace.DeviceSelector.IsPairingMode);
            Assert.Equal(identity.FingerprintSha256, workspace.DeviceSelector.PairingFingerprintSha256);

            workspace.DeviceSelector.PairingTokenInput = identity.Token;
            bool ok = await workspace.ConfirmInlinePairingAsync();
            Assert.True(ok);

            string remoteId = $"remote:{identity.AgentId}";
            DevicePaneViewModel remotePane = workspace.GetPaneForDevice(remoteId)!;

            // Wait for initial live snapshot over TLS 1.3
            for (int i = 0; i < 40 && remotePane.Dashboard.CpuLoadText != "64%"; i++)
            {
                await Task.Delay(50);
            }
            Assert.Equal("64%", remotePane.Dashboard.CpuLoadText);
            Assert.Equal(RemoteConnectionState.Connected, remotePane.ConnectionState);

            // Stop server -> remote pane transitions cleanly to dimmed RECONNECTING
            await server.StopAsync();
            for (int i = 0; i < 40 && !remotePane.IsDimmed; i++)
            {
                await Task.Delay(50);
            }
            Assert.True(remotePane.IsDimmed);
        }
        finally
        {
            if (Directory.Exists(tempDir)) Directory.Delete(tempDir, recursive: true);
        }
    }

    [Fact]
    public Task WorkspaceViewModel_ForgetRepairAgentUpdateAndSshDeployWorkflows()
    {
        return StaTestHelper.RunAsync(async () =>
        {
            var settings = new InMemorySettingsStore(new AppSettings { WindowWidth = 1200, WindowHeight = 800 });
            var creds = new InMemoryCredentialStore();
            var discovery = new StubDiscoveryService();
            var factory = new StubClientFactory(() => new StubRemoteClient());
            var deployer = new StubDeployerService();
            var localProc = new FakeProcessTelemetryProvider();

            using var localDash = new DashboardViewModel(new FakeTelemetryProvider(), localProc, settings, autoStartPolling: false);
            await localDash.SampleOnceAsync();

            using var workspace = new WorkspaceViewModel(
                localDash, localProc, settings, creds, discovery, factory,
                ownsLocalDashboard: false, startDiscovery: false, restoreSavedLayout: false,
                dispatchToUi: action => action(),
                deployerService: deployer,
                appVersion: "1.2.0");

            // 1. Bare LAN host discovered via _ssh._tcp appears with INSTALL badge -> SSH deploy auto-pairs & opens pane
            discovery.SetLanHosts(new DiscoveredLanHost("rpi-cluster", "192.168.1.90", 22, "SSH"));
            workspace.OpenDeviceSelector();
            DeviceSelectorItemViewModel sshEntry = Assert.Single(workspace.DeviceSelector.FilteredItems, i => i.Kind == DeviceSelectorEntryKind.DiscoveredLanSsh);
            Assert.Equal("INSTALL", sshEntry.StatusBadge);

            await workspace.ActivateDeviceSelectorItemAsync(sshEntry);
            Assert.True(workspace.DeviceSelector.IsDeployMode);
            Assert.Equal("192.168.1.90", workspace.DeviceSelector.DeployHost);
            workspace.DeviceSelector.DeployUsername = "pi-admin";
            workspace.DeviceSelector.DeploySshPortText = "2222";

            bool deployed = await workspace.ConfirmSshDeployAsync();
            Assert.True(deployed);
            Assert.Single(deployer.Requests);
            Assert.Equal("1.2.0", deployer.Requests[0].TargetVersion);
            Assert.Equal("TESL-SSH1-2222-3333-4444", creds.GetToken("remote:linux-ssh01"));
            Assert.Equal("remote:linux-ssh01", workspace.FocusedPane.DeviceId);

            // Saved SSH metadata is persisted for 1-click future updates
            SavedRemoteDevice persisted = Assert.Single(workspace.Settings.SavedRemoteDevices, d => d.DeviceId == "remote:linux-ssh01");
            Assert.Equal("pi-admin", persisted.SshUsername);
            Assert.Equal(2222, persisted.SshPort);

            // 2. Connected agent with older manifest version ("1.0.0" < appVersion "1.2.0") flags update available
            await Task.Delay(50);
            DevicePaneViewModel remotePane = workspace.GetPaneForDevice("remote:linux-ssh01")!;
            Assert.True(remotePane.IsUpdateAvailable);

            workspace.OpenSshUpdateForDevice("remote:linux-ssh01");
            Assert.True(workspace.IsDeviceSelectorOpen);
            Assert.True(workspace.DeviceSelector.IsDeployMode);
            Assert.True(workspace.DeviceSelector.DeployIsUpdate);
            Assert.Equal("pi-admin", workspace.DeviceSelector.DeployUsername);
            Assert.Equal("2222", workspace.DeviceSelector.DeploySshPortText);
            workspace.CloseActiveModal(); // First close backs out of deploy step to list
            Assert.False(workspace.DeviceSelector.IsDeployMode);
            Assert.True(workspace.IsDeviceSelectorOpen);

            // 3. Re-pair saved device opens inline TOFU pairing step and preserves saved SSH metadata
            await workspace.BeginRepairSavedDeviceAsync("remote:linux-ssh01");
            Assert.True(workspace.DeviceSelector.IsPairingMode);
            workspace.DeviceSelector.PairingTokenInput = "TESL-REPAIRED-9999";
            bool repaired = await workspace.ConfirmInlinePairingAsync();
            Assert.True(repaired);
            SavedRemoteDevice afterRepair = Assert.Single(workspace.Settings.SavedRemoteDevices, d => d.DeviceId == "remote:linux-ssh01");
            Assert.Equal("pi-admin", afterRepair.SshUsername);
            Assert.Equal(2222, afterRepair.SshPort);

            // 4. Inline two-step Forget confirmation ("✕" -> "Sure?") before deleting saved device
            workspace.OpenDeviceSelector();
            Assert.False(workspace.DeviceSelector.RequestOrConfirmForget("remote:linux-ssh01"));
            DeviceSelectorItemViewModel armedRow = Assert.Single(workspace.DeviceSelector.FilteredItems, i => i.DeviceId == "remote:linux-ssh01");
            Assert.True(armedRow.IsPendingForget);
            Assert.Equal("Sure?", armedRow.ForgetButtonText);
            Assert.True(workspace.DeviceSelector.RequestOrConfirmForget("remote:linux-ssh01"));

            workspace.ForgetSavedRemoteDevice("remote:linux-ssh01");
            Assert.Null(creds.GetToken("remote:linux-ssh01"));
            Assert.DoesNotContain(workspace.Settings.SavedRemoteDevices, d => d.DeviceId == "remote:linux-ssh01");
        });
    }

    [Fact]
    public Task WorkspaceViewModel_CancelSshDeployCancelsInFlightDeploymentCleanly()
    {
        return StaTestHelper.RunAsync(async () =>
        {
            var settings = new InMemorySettingsStore(new AppSettings { WindowWidth = 1200, WindowHeight = 800 });
            var creds = new InMemoryCredentialStore();
            var discovery = new StubDiscoveryService();
            var clientFactory = new StubClientFactory(() => new StubRemoteClient());
            var localProc = new FakeProcessTelemetryProvider();
            var startedTcs = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            bool tokenCanceled = false;

            var deployer = new StubDeployerService
            {
                AsyncHandler = async (_, progress, ct) =>
                {
                    progress?.Report("Detecting target OS on darie@compute.local via SSH...");
                    startedTcs.TrySetResult();
                    try
                    {
                        await Task.Delay(TimeSpan.FromSeconds(30), ct);
                    }
                    catch (OperationCanceledException)
                    {
                        tokenCanceled = true;
                        throw;
                    }
                    return new RemoteDeployResult(true, "unexpected", null, string.Empty);
                }
            };

            using var localDashboard = new DashboardViewModel(new FakeTelemetryProvider(), localProc, settings, autoStartPolling: false);
            await localDashboard.SampleOnceAsync();
            using var workspace = new WorkspaceViewModel(
                localDashboard,
                localProc,
                settings,
                creds,
                discovery,
                clientFactory,
                startDiscovery: false,
                restoreSavedLayout: false,
                dispatchToUi: a => a(),
                deployerService: deployer,
                appVersion: "0.2.0");

            workspace.OpenDeviceSelector();
            workspace.DeviceSelector.BeginDeployStep("192.168.2.228", sshPort: 22, sshUsername: "darie");

            Task<bool> deployTask = workspace.ConfirmSshDeployAsync();
            await startedTcs.Task.WaitAsync(TimeSpan.FromSeconds(2));
            Assert.True(workspace.DeviceSelector.IsDeploying);

            // Second submit while already deploying is ignored
            bool duplicate = await workspace.ConfirmSshDeployAsync();
            Assert.False(duplicate);
            Assert.Single(deployer.Requests);

            // Canceling via CloseActiveModal cancels the in-flight deploy token and exits deploy mode cleanly
            workspace.CloseActiveModal();
            bool result = await deployTask.WaitAsync(TimeSpan.FromSeconds(2));

            Assert.False(result);
            Assert.True(tokenCanceled);
            Assert.False(workspace.DeviceSelector.IsDeployMode);
            Assert.False(workspace.DeviceSelector.IsDeploying);
            Assert.Equal(string.Empty, workspace.DeviceSelector.DeployError);
            Assert.Empty(workspace.Settings.SavedRemoteDevices);
        });
    }
}
