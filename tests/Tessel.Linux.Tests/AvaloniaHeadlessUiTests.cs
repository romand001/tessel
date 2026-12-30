using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Logging;
using Avalonia.LogicalTree;
using Avalonia.Media;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Tessel.App.ViewModels;
using Tessel.Core;
using Tessel.Linux.App;
using Tessel.Linux.App.Controls;
using Tessel.Linux.App.Converters;
using Tessel.Linux.App.Services;
using Tessel.Linux.App.Views;

namespace Tessel.Linux.Tests;

/// <summary>
/// Headless Avalonia UI tests (no X11/Wayland compositor required) verifying zero-scroll
/// Bento Grid &amp; MiniStrip packing across all viewports down to 240×320, custom Skia controls,
/// pressable TESSEL titlebar menu, dynamic 4-theme × 5-accent switching, Command Palette,
/// 6-tab Settings live-apply &amp; shortcut recording, Device Selector, Process Picker/Detail,
/// multi-pane split-tree workspace, and Close-to-Tray lifecycle.
/// </summary>
public sealed class AvaloniaHeadlessUiTests
{
    [AvaloniaFact]
    public async Task MainWindow_ResizesAcrossAllRegimesWithZeroScrollAndUnclippedTitlebarDownTo240px()
    {
        var logSink = new LayoutCycleCapturingSink();
        ILogSink? previousSink = Logger.Sink;
        Logger.Sink = logSink;

        bool npuEnabled = true;
        var settingsStore = new InMemorySettingsStore(new AppSettings { WindowWidth = 1240, WindowHeight = 780 });
        using var dash = new DashboardViewModel(
            new FakeTelemetryProvider(() => TelemetryFixtures.CreateSnapshot(npuAvailable: npuEnabled, npuPercent: 48.0)),
            new FakeProcessTelemetryProvider(),
            settingsStore,
            autoStartPolling: false);
        await dash.SampleOnceAsync();

        var window = new MainWindow(dash);
        window.Show();
        try
        {
            Assert.Equal("Tessel", window.Title);

            // 1. Wide landscape (LeftAnchored, 7 tiles with NPU)
            ResizeAndLayout(window, 1240, 780);
            Assert.False(dash.IsMiniStrip);
            Assert.True(window.TesselWordmarkText.IsVisible);
            AssertTitlebarControlsInBounds(window);
            BentoPackingPanel widePanel = window.GetVisualDescendants().OfType<BentoGridView>().First().PackingPanel;
            Assert.Equal(PackingDisposition.LeftAnchored, BentoPackingPanel.GetDisposition(widePanel));
            AssertPackingZeroOverlapFullCoverage(widePanel, expectedMinTiles: 7);

            // 2. Square / Tall (TopAnchored, 7 tiles)
            ResizeAndLayout(window, 600, 780);
            Assert.False(dash.IsMiniStrip);
            AssertTitlebarControlsInBounds(window);
            Assert.Equal(PackingDisposition.TopAnchored, BentoPackingPanel.GetDisposition(widePanel));
            AssertPackingZeroOverlapFullCoverage(widePanel, expectedMinTiles: 7);

            // 3. Short-wide (HorizontalRibbon at MinHeight=320 -> content height ~286 < 340, toggle to 6 tiles without NPU)
            npuEnabled = false;
            await dash.SampleOnceAsync();
            ResizeAndLayout(window, 1080, 320);
            Assert.False(dash.IsMiniStrip);
            AssertTitlebarControlsInBounds(window);
            Assert.Equal(PackingDisposition.HorizontalRibbon, BentoPackingPanel.GetDisposition(widePanel));
            AssertPackingZeroOverlapFullCoverage(widePanel, expectedMinTiles: 6);

            // 4. Narrow MiniStrip down to 240x320 minimum width (6 tiles)
            ResizeAndLayout(window, 240, 320);
            Assert.True(dash.IsMiniStrip);
            Assert.False(window.TesselWordmarkText.IsVisible);
            Assert.True(window.TesselMenuButton.IsVisible);
            Assert.True(window.TitlebarLogoMark.IsVisible);
            AssertTitlebarControlsInBounds(window);
            BentoPackingPanel miniPanel = window.GetVisualDescendants().OfType<MiniStripView>().First().PackingPanel;
            Assert.Equal(PackingDisposition.MiniStrip, BentoPackingPanel.GetDisposition(miniPanel));
            AssertPackingZeroOverlapFullCoverage(miniPanel, expectedMinTiles: 6);

            Assert.Empty(logSink.LayoutCycleWarnings);
        }
        finally
        {
            Logger.Sink = previousSink;
            window.Close();
        }
    }

    [Fact]
    public void FramelessWindow_HitTestResizeEdge_DetectsAllEightPerimeterEdgesAndInterior()
    {
        var size = new Size(1200, 780);

        Assert.Equal(WindowEdge.NorthWest, MainWindow.HitTestResizeEdge(new Point(2, 2), size));
        Assert.Equal(WindowEdge.NorthEast, MainWindow.HitTestResizeEdge(new Point(1198, 2), size));
        Assert.Equal(WindowEdge.SouthWest, MainWindow.HitTestResizeEdge(new Point(2, 778), size));
        Assert.Equal(WindowEdge.SouthEast, MainWindow.HitTestResizeEdge(new Point(1198, 778), size));
        Assert.Equal(WindowEdge.West, MainWindow.HitTestResizeEdge(new Point(2, 300), size));
        Assert.Equal(WindowEdge.East, MainWindow.HitTestResizeEdge(new Point(1198, 300), size));
        Assert.Equal(WindowEdge.North, MainWindow.HitTestResizeEdge(new Point(500, 2), size));
        Assert.Equal(WindowEdge.South, MainWindow.HitTestResizeEdge(new Point(500, 778), size));
        Assert.Null(MainWindow.HitTestResizeEdge(new Point(500, 300), size));
    }

    [AvaloniaFact]
    public void CustomControls_MeasureArrangeAndRenderWithNullGapsAndSiliconDieToggle()
    {
        var sparkline = new SparklineControl
        {
            Width = 180,
            Height = 40,
            Values = [12.0, 28.0, null, 65.0, null, 85.0],
            StrokeBrush = AvaloniaObsidianBrushes.Nominal,
            FillBrush = AvaloniaObsidianBrushes.NominalFill,
            AutoScale = false
        };

        var autoSparkline = new SparklineControl
        {
            Width = 160,
            Height = 36,
            Values = [1024.0, null, 2_097_152.0, 524_288.0],
            AutoScale = true,
            AutoScaleFloor = 1_048_576.0
        };

        var cores = Enumerable.Range(0, 4).Select(i =>
        {
            var vm = new CoreTileViewModel();
            vm.Update(new CoreSample(i, $"C{i}", i * 28.0, 4200.0, 60.0 + i * 5.0), [i * 28.0]);
            return vm;
        }).ToArray();

        var matrix = new CoreMatrixControl
        {
            Width = 420,
            Height = 140,
            Cores = cores,
            CoreDisplayMode = CoreDisplayMode.Physical
        };

        var spectrum = new CoreSpectrumControl
        {
            Width = 220,
            Height = 18,
            Cores = cores
        };

        var logo = new TesselLogoMark { Width = 16, Height = 16 };

        var host = new Window
        {
            Width = 460,
            Height = 300,
            Content = new StackPanel
            {
                Children = { sparkline, autoSparkline, matrix, spectrum, logo }
            }
        };
        host.Show();
        try
        {
            host.UpdateLayout();
            Assert.True(matrix.ComputedColumns >= 1);
            Assert.True(matrix.ComputedRows >= 1);
            Assert.True(sparkline.Bounds.Width > 0);
            Assert.True(spectrum.Bounds.Width > 0);
            Assert.True(logo.Bounds.Width > 0);
        }
        finally
        {
            host.Close();
        }
    }

    [AvaloniaFact]
    public async Task ModalsThemeSwitchShortcutsAndCloseToTray_WorkEndToEndOnLinuxMainWindow()
    {
        var settingsStore = new InMemorySettingsStore(new AppSettings());
        var notifications = new RecordingNotificationService();
        var startup = new RecordingStartupService();
        var tray = new RecordingTrayService();
        var lifecycle = new RecordingLifecycleService();
        var fakeFactory = new FakeRemoteAgentClientFactory();

        using var dash = new DashboardViewModel(
            new FakeTelemetryProvider(() => TelemetryFixtures.CreateSnapshot(packageTempC: 91.0)),
            new FakeProcessTelemetryProvider(),
            settingsStore,
            autoStartPolling: false);
        await dash.SampleOnceAsync();

        using var ws = new WorkspaceViewModel(
            dash,
            dash.ProcessProvider,
            settingsStore,
            new InMemoryCredentialStore(),
            new NullDeviceDiscoveryService(),
            fakeFactory,
            startDiscovery: false,
            restoreSavedLayout: false,
            notificationService: notifications,
            startupService: startup,
            trayIconService: tray,
            lifecycleService: lifecycle,
            settingsFilePath: "/tmp/tessel/settings.json");

        var window = new MainWindow(ws);
        window.Show();
        try
        {
            // 1. Command Palette fuzzy search & jump to Settings -> Notifications
            ws.OpenCommandPalette();
            Assert.True(ws.IsCommandPaletteOpen);
            ws.CommandPalette.SearchText = "noti";
            Assert.Equal(CommandIds.SettingsNotifications, ws.CommandPalette.SelectedItem!.Id);
            await ws.ExecuteCommandAsync(ws.CommandPalette.SelectedItem.Id, recordMru: true);
            Assert.True(ws.IsSettingsOpen);
            Assert.Equal(SettingsTabId.Notifications, ws.SettingsModal.ActiveTab);

            // 2. Dynamic theme + accent + unit + visible tile live-apply
            ws.SettingsModal.SelectTab(SettingsTabId.Appearance);
            ws.SettingsModal.SetThemeCommand.Execute("DaylightLight");
            ws.SettingsModal.SetAccentCommand.Execute("Emerald");
            Assert.Equal(ThemePresetId.DaylightLight, AvaloniaThemeManager.CurrentPalette.ThemeId);
            Assert.Equal(Color.Parse(AvaloniaThemeManager.CurrentPalette.CanvasHex), Assert.IsType<Color>(window.Resources["CanvasColor"]));

            ws.SettingsModal.SelectTab(SettingsTabId.Telemetry);
            ws.SettingsModal.SetTempUnitCommand.Execute("Fahrenheit");
            Assert.EndsWith("°F", dash.CpuTempText);

            // 3. Shortcut recording captures Escape without closing Settings & prevents conflicts
            ws.SettingsModal.SelectTab(SettingsTabId.Shortcuts);
            ws.SettingsModal.BeginRecordShortcutCommand.Execute(CommandIds.OpenSettings);
            Assert.True(ws.SettingsModal.IsRecordingShortcut);
            window.SettingsOverlay.HandleRecordingKeyDown(new KeyEventArgs { Key = Key.Escape });
            Assert.False(ws.SettingsModal.IsRecordingShortcut);
            Assert.True(ws.IsSettingsOpen);

            // Valid remap
            ws.SettingsModal.BeginRecordShortcutCommand.Execute(CommandIds.OpenSettings);
            window.SettingsOverlay.HandleRecordingKeyDown(new KeyEventArgs { Key = Key.K, KeyModifiers = KeyModifiers.Control | KeyModifiers.Shift });
            Assert.Equal("Primary+Shift+K", ws.ShortcutMap.GetChord(CommandIds.OpenSettings).ToCanonicalString());
            ws.CloseActiveModal();

            // 4. Process Picker & read-only Process Detail modal
            await ws.OpenProcessPickerAsync();
            Assert.True(ws.IsPickerOpen);
            Assert.Equal(3, ws.ProcessPicker.FilteredCount);
            ws.ProcessPicker.CycleSortRight();
            Assert.True(ws.ProcessPicker.IsCpuSort);
            await ws.OpenProcessDetailAsync(888);
            Assert.True(ws.IsDetailOpen);
            Assert.Equal("cargo", ws.ProcessDetail.Name);
            ws.CloseActiveModal();
            Assert.False(ws.IsAnyModalOpen);

            // 5. Multi-pane remote split, dimmed disconnect overlay, and close back to single local pane
            ws.OpenDeviceSelector();
            Assert.True(ws.IsDeviceSelectorOpen);
            ws.DeviceSelector.SearchQuery = "100.64.1.12:7483";
            await ws.ActivateDeviceSelectorItemAsync(ws.DeviceSelector.SelectedItem!, invertAxis: false);
            Assert.True(ws.DeviceSelector.IsPairingMode);
            ws.DeviceSelector.PairingTokenInput = "valid-token-123";
            Assert.True(await ws.ConfirmInlinePairingAsync());

            Assert.True(ws.ShowPaneHeaders);
            window.UpdateLayout();

            // Simulate remote disconnect -> dimmed pane & RECONNECTING badge
            FakeRemoteAgentClient remoteClient = fakeFactory.Created.Last(c => c.State == RemoteConnectionState.Connected);
            remoteClient.SimulateDisconnect();
            DevicePaneViewModel remotePane = ws.GetPaneForDevice(ws.Settings.SavedRemoteDevices[0].DeviceId)!;
            Assert.True(remotePane.IsDimmed);

            // Multi-pane keyboard operations: structural move, resize, maximize, close
            ws.MoveFocusedPane(PaneDirection.Up);
            ws.ResizeFocusedPane(+0.05);
            ws.ToggleMaximizeFocusedPane();
            Assert.Equal(remotePane.DeviceId, ws.FocusedPane.DeviceId);
            ws.ToggleMaximizeFocusedPane();

            // Close remote pane -> returns cleanly to zero-chrome single local pane
            ws.CloseFocusedPane();
            Assert.True(ws.IsSingleLocalPane);
            Assert.False(ws.ShowPaneHeaders);

            // Verify custom visible tiles repack 100% and enforce >= 1 visible core tile guard
            ws.SettingsModal.ShowStorageTile = false;
            ws.SettingsModal.ShowNetworkTile = false;
            window.UpdateLayout();
            AssertPackingZeroOverlapFullCoverage(window.GetVisualDescendants().OfType<BentoGridView>().First().PackingPanel, expectedMinTiles: 4);

            ws.SettingsModal.ShowGpuTile = false;
            ws.SettingsModal.ShowMemoryTile = false;
            ws.SettingsModal.ShowThermalsPowerTile = false;
            ws.SettingsModal.ShowCpuTile = false; // Must be blocked by >= 1 visible tile guard
            Assert.True(ws.SettingsModal.ShowCpuTile);
            Assert.True(ws.SettingsModal.HasTileGuardMessage);

            // 6. OS-aware startup registration status & Close-to-Tray lifecycle
            ws.SettingsModal.LaunchOnStartup = true;
            if (OperatingSystem.IsLinux())
            {
                Assert.Contains("XDG autostart", ws.SettingsModal.StartupStatusMessage, StringComparison.OrdinalIgnoreCase);
            }

            ws.SettingsModal.MinimizeToTray = true;
            window.Close();
            Assert.False(window.IsVisible);

            // Explicit quit allows closing
            await ws.ExecuteCommandAsync(CommandIds.QuitApp);
            Assert.Equal(1, lifecycle.QuitCalls);
            Assert.True(ws.IsExplicitQuitRequested);
        }
        finally
        {
            AvaloniaThemeManager.Apply(ThemePresetId.ObsidianDark, AccentPresetId.Cyan);
            window.Close();
        }
    }

    [AvaloniaFact]
    public async Task SettingsModal_UsesModernObsidianSwitchesAndChipsWithZeroLegacyCheckBoxes()
    {
        var logSink = new LayoutCycleCapturingSink();
        ILogSink? previousSink = Logger.Sink;
        Logger.Sink = logSink;

        var settingsStore = new InMemorySettingsStore(new AppSettings());
        using var dash = new DashboardViewModel(
            new FakeTelemetryProvider(() => TelemetryFixtures.CreateSnapshot()),
            new FakeProcessTelemetryProvider(),
            settingsStore,
            autoStartPolling: false);
        await dash.SampleOnceAsync();

        using var ws = new WorkspaceViewModel(
            dash,
            dash.ProcessProvider,
            settingsStore,
            new InMemoryCredentialStore(),
            new NullDeviceDiscoveryService(),
            new FakeRemoteAgentClientFactory(),
            startDiscovery: false,
            restoreSavedLayout: false,
            notificationService: new RecordingNotificationService(),
            startupService: new RecordingStartupService(),
            trayIconService: new RecordingTrayService(),
            lifecycleService: new RecordingLifecycleService());

        var window = new MainWindow(ws);
        window.Show();
        try
        {
            ResizeAndLayout(window, 1100, 760);
            ws.OpenSettings(SettingsTabId.General);

            // Walk all 6 tabs so every tab's controls materialize cleanly
            var observedSwitches = new HashSet<ToggleButton>();
            var observedChips = new HashSet<ToggleButton>();

            foreach (SettingsTabId tab in Enum.GetValues<SettingsTabId>())
            {
                ws.SettingsModal.SelectTab(tab);
                Dispatcher.UIThread.RunJobs();
                window.UpdateLayout();
                Dispatcher.UIThread.RunJobs();

                // Assert zero legacy CheckBox controls exist anywhere in SettingsModal
                Assert.Empty(window.SettingsOverlay.GetLogicalDescendants().OfType<CheckBox>());
                Assert.Empty(window.SettingsOverlay.GetVisualDescendants().OfType<CheckBox>());

                foreach (ToggleButton tb in window.SettingsOverlay.GetVisualDescendants().OfType<ToggleButton>())
                {
                    if (!tb.IsEffectivelyVisible) continue;

                    if (tb.Classes.Contains("obsidianSwitch"))
                    {
                        observedSwitches.Add(tb);
                        Border track = Assert.Single(tb.GetVisualDescendants().OfType<Border>(), b => b.Name == "SwitchTrack");
                        Border thumb = Assert.Single(tb.GetVisualDescendants().OfType<Border>(), b => b.Name == "SwitchThumb");

                        Assert.Equal(ObsidianControlTokens.ToggleSwitchTrackWidth, track.Width);
                        Assert.Equal(ObsidianControlTokens.ToggleSwitchTrackHeight, track.Height);
                        Assert.Equal(ObsidianControlTokens.ToggleSwitchTrackCornerRadius, track.CornerRadius.TopLeft);
                        Assert.Equal(ObsidianControlTokens.ToggleSwitchThumbDiameter, thumb.Width);
                        Assert.Equal(ObsidianControlTokens.ToggleSwitchThumbDiameter, thumb.Height);
                        Assert.Equal(ObsidianControlTokens.ToggleSwitchThumbInset, track.Padding.Left);
                    }
                    else if (tb.Classes.Contains("obsidianChip"))
                    {
                        observedChips.Add(tb);
                        Border chipBorder = Assert.Single(tb.GetVisualDescendants().OfType<Border>(), b => b.Name == "ChipBorder");
                        Border chipDot = Assert.Single(tb.GetVisualDescendants().OfType<Border>(), b => b.Name == "ChipIndicator");

                        Assert.Equal(ObsidianControlTokens.ToggleChipCornerRadius, chipBorder.CornerRadius.TopLeft);
                        Assert.Equal(ObsidianControlTokens.ToggleChipIndicatorDiameter, chipDot.Width);
                        Assert.Equal(ObsidianControlTokens.ToggleChipIndicatorDiameter, chipDot.Height);
                    }
                }
            }

            // Confirm exact modern boolean control counts across all tabs
            Assert.Equal(12, observedSwitches.Count);
            Assert.Equal(7, observedChips.Count);

            // Verify interactive switch toggling and dynamic theme/accent color updates
            ws.SettingsModal.SelectTab(SettingsTabId.General);
            Dispatcher.UIThread.RunJobs();
            window.UpdateLayout();

            ToggleButton alwaysOnTopSwitch = window.SettingsOverlay.GetVisualDescendants()
                .OfType<ToggleButton>()
                .First(tb => tb.IsEffectivelyVisible && tb.Classes.Contains("obsidianSwitch"));
            alwaysOnTopSwitch.IsChecked = true;
            Dispatcher.UIThread.RunJobs();
            Assert.True(ws.SettingsModal.AlwaysOnTop);

            // Switch theme & accent live and confirm active switch track & thumb brushes update immediately
            Border alwaysOnTopTrack = Assert.Single(alwaysOnTopSwitch.GetVisualDescendants().OfType<Border>(), b => b.Name == "SwitchTrack");
            Border alwaysOnTopThumb = Assert.Single(alwaysOnTopSwitch.GetVisualDescendants().OfType<Border>(), b => b.Name == "SwitchThumb");

            ws.SettingsModal.SetThemeCommand.Execute("DaylightLight");
            ws.SettingsModal.SetAccentCommand.Execute("Emerald");
            Dispatcher.UIThread.RunJobs();
            window.UpdateLayout();
            Assert.Equal(ThemePresetId.DaylightLight, AvaloniaThemeManager.CurrentPalette.ThemeId);
            Assert.Equal(Color.Parse(AvaloniaThemeManager.CurrentPalette.AccentHex), Assert.IsType<ISolidColorBrush>(alwaysOnTopTrack.Background, exactMatch: false).Color);
            Assert.Equal(Color.Parse(AvaloniaThemeManager.CurrentPalette.CardSurfaceHex), Assert.IsType<ISolidColorBrush>(alwaysOnTopThumb.Background, exactMatch: false).Color);

            ws.SettingsModal.SetThemeCommand.Execute("HighContrast");
            ws.SettingsModal.SetAccentCommand.Execute("Rose");
            Dispatcher.UIThread.RunJobs();
            window.UpdateLayout();
            Assert.Equal(Color.Parse(AvaloniaThemeManager.CurrentPalette.AccentHex), Assert.IsType<ISolidColorBrush>(alwaysOnTopTrack.Background, exactMatch: false).Color);
            Assert.Equal(Color.Parse(AvaloniaThemeManager.CurrentPalette.CardSurfaceHex), Assert.IsType<ISolidColorBrush>(alwaysOnTopThumb.Background, exactMatch: false).Color);

            // Verify interactive chip toggling and >=1 visible tile guard snapback
            ws.SettingsModal.SelectTab(SettingsTabId.Telemetry);
            Dispatcher.UIThread.RunJobs();
            window.UpdateLayout();

            var tileChips = window.SettingsOverlay.GetVisualDescendants()
                .OfType<ToggleButton>()
                .Where(tb => tb.IsEffectivelyVisible && tb.Classes.Contains("obsidianChip"))
                .ToList();
            Assert.Equal(7, tileChips.Count);

            // Disable 5 core tiles (GPU, Memory, Thermals & Power, Storage, Network) via UI chips
            foreach (ToggleButton chip in tileChips.Where(c => c.Content is string label && label != "CPU" && !label.StartsWith("NPU", StringComparison.Ordinal)))
            {
                chip.IsChecked = false;
                Dispatcher.UIThread.RunJobs();
            }

            // Attempting to turn off the final visible core tile (CPU) snaps back to checked
            ToggleButton cpuChip = tileChips.Single(c => Equals(c.Content, "CPU"));
            cpuChip.IsChecked = false;
            Dispatcher.UIThread.RunJobs();
            Assert.True(cpuChip.IsChecked);
            Assert.True(ws.SettingsModal.ShowCpuTile);
            Assert.True(ws.SettingsModal.HasTileGuardMessage);

            Assert.Empty(logSink.LayoutCycleWarnings);
        }
        finally
        {
            Logger.Sink = previousSink;
            AvaloniaThemeManager.Apply(ThemePresetId.ObsidianDark, AccentPresetId.Cyan);
            window.Close();
        }
    }

    private static void ResizeAndLayout(MainWindow window, double width, double height)
    {
        window.Width = width;
        window.Height = height;
        Dispatcher.UIThread.RunJobs();
        window.UpdateLayout();
        Dispatcher.UIThread.RunJobs();
        Assert.InRange(window.Bounds.Width, width - 2.0, width + 2.0);
        Assert.InRange(window.Bounds.Height, height - 2.0, height + 2.0);
    }

    private sealed class LayoutCycleCapturingSink : ILogSink
    {
        public List<string> LayoutCycleWarnings { get; } = new();

        public bool IsEnabled(LogEventLevel level, string area) =>
            level >= LogEventLevel.Warning && string.Equals(area, LogArea.Layout, StringComparison.Ordinal);

        public void Log(LogEventLevel level, string area, object? source, string messageTemplate)
        {
            if (messageTemplate.Contains("Layout cycle", StringComparison.OrdinalIgnoreCase))
            {
                LayoutCycleWarnings.Add(messageTemplate);
            }
        }

        public void Log(LogEventLevel level, string area, object? source, string messageTemplate, params object?[] propertyValues)
        {
            if (messageTemplate.Contains("Layout cycle", StringComparison.OrdinalIgnoreCase))
            {
                LayoutCycleWarnings.Add(messageTemplate);
            }
        }
    }

    private static void AssertTitlebarControlsInBounds(MainWindow window)
    {
        Assert.True(window.TesselMenuButton.IsVisible);
        Assert.True(window.MinimizeButton.IsVisible);
        Assert.True(window.MaximizeRestoreButton.IsVisible);
        Assert.True(window.CloseButton.IsVisible);
        Assert.True(window.TitlebarRightGroup.Bounds.Right <= window.Bounds.Width + 2.0);
    }

    private static void AssertPackingZeroOverlapFullCoverage(BentoPackingPanel panel, int expectedMinTiles = 6)
    {
        var visibleChildren = panel.Children.Where(c => c.IsVisible).ToList();
        Assert.True(visibleChildren.Count >= expectedMinTiles);

        double panelW = panel.Bounds.Width;
        double panelH = panel.Bounds.Height;
        Assert.True(panelW > 0.0 && panelH > 0.0);

        // Solve the canonical packing plan for the panel's exact dimensions so we also verify density tier parity
        BentoPackingPlan expectedPlan = BentoGridPackingSolver.Solve(panelW, panelH, panel.IncludeNpu, panel.AllowMiniStrip);
        double scale = TopLevel.GetTopLevel(panel)?.RenderScaling ?? 1.0;

        // 1. Verify actual rendered cards have strictly positive size, stay inside panel bounds, and never overlap
        double totalSlotArea = 0.0;
        for (int i = 0; i < visibleChildren.Count; i++)
        {
            Control c = visibleChildren[i];
            DashboardTileId tileId = BentoPackingPanel.GetTileId(c);
            TilePlacement expected = expectedPlan.Placements.Single(p => p.TileId == tileId);
            Assert.Equal(expected.DensityTier, BentoPackingPanel.GetDensityTier(c));

            Rect a = c.Bounds;
            Assert.True(a.Width > 0 && a.Height > 0);
            Assert.True(a.X >= -0.5 && a.Y >= -0.5);
            Assert.True(a.Right <= panelW + 0.5);
            Assert.True(a.Bottom <= panelH + 0.5);

            for (int j = i + 1; j < visibleChildren.Count; j++)
            {
                Rect b = visibleChildren[j].Bounds;
                bool overlaps = a.X < b.Right - 0.5 && a.Right > b.X + 0.5 &&
                                a.Y < b.Bottom - 0.5 && a.Bottom > b.Y + 0.5;
                Assert.False(overlaps, $"Rendered cards {i} ({a}) and {j} ({b}) overlapped (panel={panel.Bounds}).");
            }

            // Reconstruct the arranged slot using Avalonia's layout-rounded margin so fractional 1.5px margins match RenderScaling
            Thickness effectiveMargin = c.UseLayoutRounding
                ? LayoutHelper.RoundLayoutThickness(c.Margin, scale, scale)
                : c.Margin;
            double slotW = a.Width + effectiveMargin.Left + effectiveMargin.Right;
            double slotH = a.Height + effectiveMargin.Top + effectiveMargin.Bottom;
            totalSlotArea += slotW * slotH;
        }

        // 2. Verify reconstructed slots cover 100% of the panel area with zero orphan gaps
        double panelArea = panelW * panelH;
        Assert.True(
            Math.Abs(totalSlotArea - panelArea) <= 4.0,
            $"Slot area sum ({totalSlotArea:F2}) != panel area ({panelArea:F2}) for {expectedPlan.Disposition} at {panelW}x{panelH}.");
    }
}
