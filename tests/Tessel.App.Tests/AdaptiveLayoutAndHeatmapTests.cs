using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Tessel.App.Controls;
using Tessel.App.ViewModels;
using Tessel.App.Views;
using Tessel.Core;

namespace Tessel.App.Tests;

/// <summary>
/// Non-elevated STA WPF integration tests covering zero-scrollbars, zero-overlap/zero-clipping
/// Measure/Arrange across all viewport regimes, Unified Thermals &amp; Power, Silicon Die Heatmap
/// Physical/Logical toggling, and DataBinding trace integrity.
/// </summary>
public sealed class AdaptiveLayoutAndHeatmapTests
{
    public static IEnumerable<object[]> BentoViewportCases()
    {
        (double W, double H, PackingDisposition Expected)[] viewports =
        [
            (1440, 900, PackingDisposition.LeftAnchored),
            (1080, 1080, PackingDisposition.TopAnchored),
            (500, 800, PackingDisposition.TopAnchored),
            (1200, 310, PackingDisposition.HorizontalRibbon),
            (380, 320, PackingDisposition.HorizontalRibbon)
        ];

        foreach ((double w, double h, PackingDisposition disp) in viewports)
        {
            yield return [w, h, false, disp];
            yield return [w, h, true, disp];
        }
    }

    public static IEnumerable<object[]> MiniStripViewportCases()
    {
        (double W, double H)[] viewports =
        [
            (360, 680),
            (240, 320)
        ];

        foreach ((double w, double h) in viewports)
        {
            yield return [w, h, false];
            yield return [w, h, true];
        }
    }

    [Theory]
    [MemberData(nameof(BentoViewportCases))]
    public Task BentoGridView_ZeroScrollZeroOverlapZeroClipping_AcrossAllRegimesAndNpuStates(
        double width,
        double height,
        bool includeNpu,
        PackingDisposition expectedDisposition)
    {
        return StaTestHelper.RunAsync(async () =>
        {
            using DashboardViewModel vm = await CreateSampledViewModelAsync(includeNpu, physicalCores: 12, logicalThreads: 24);
            vm.UpdateViewportSize(width, height);

            var view = new BentoGridView
            {
                DataContext = vm,
                Width = width,
                Height = height
            };

            HostAndLayout(view, width, height);

            // 1. Zero ScrollViewers anywhere in BentoGridView
            Assert.Empty(FindVisualChildren<ScrollViewer>(view));

            // 2. Verify BentoPackingPanel disposition, visible tile count, bounds, overlap, area, and clipping
            BentoPackingPanel panel = Assert.Single(FindVisualChildren<BentoPackingPanel>(view));
            Assert.Equal(expectedDisposition, BentoPackingPanel.GetDisposition(panel));

            List<Border> visibleTiles = panel.Children.OfType<Border>()
                .Where(b => b.Visibility == Visibility.Visible)
                .ToList();
            List<Border> collapsedTiles = panel.Children.OfType<Border>()
                .Where(b => b.Visibility == Visibility.Collapsed)
                .ToList();

            Assert.Equal(includeNpu ? 7 : 6, visibleTiles.Count);
            Assert.Equal(includeNpu ? 0 : 1, collapsedTiles.Count);
            if (!includeNpu)
            {
                Assert.Equal(DashboardTileId.Npu, BentoPackingPanel.GetTileId(collapsedTiles[0]));
            }

            AssertPackingAndNoClipping(panel, visibleTiles, includeNpu);
        });
    }

    [Theory]
    [MemberData(nameof(MiniStripViewportCases))]
    public Task MiniStripView_ZeroScrollZeroOverlapZeroClipping_AcrossNarrowViewportsAndNpuStates(
        double width,
        double height,
        bool includeNpu)
    {
        return StaTestHelper.RunAsync(async () =>
        {
            using DashboardViewModel vm = await CreateSampledViewModelAsync(includeNpu, physicalCores: 12, logicalThreads: 24);
            vm.UpdateViewportSize(width, height);

            var view = new MiniStripView
            {
                DataContext = vm,
                Width = width,
                Height = height
            };

            HostAndLayout(view, width, height);

            // 1. Zero ScrollViewers anywhere in MiniStripView
            Assert.Empty(FindVisualChildren<ScrollViewer>(view));

            // 2. Verify MiniStrip disposition, visible tile count, bounds, overlap, area, and clipping
            BentoPackingPanel panel = Assert.Single(FindVisualChildren<BentoPackingPanel>(view));
            Assert.Equal(PackingDisposition.MiniStrip, BentoPackingPanel.GetDisposition(panel));

            List<Border> visibleTiles = panel.Children.OfType<Border>()
                .Where(b => b.Visibility == Visibility.Visible)
                .ToList();

            Assert.Equal(includeNpu ? 7 : 6, visibleTiles.Count);
            AssertPackingAndNoClipping(panel, visibleTiles, includeNpu);
        });
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public Task MainWindow_At380x320_RendersBentoGridInHorizontalRibbonWithoutScrollOverlapOrClipping(bool includeNpu)
    {
        return StaTestHelper.RunAsync(async () =>
        {
            using DashboardViewModel vm = await CreateSampledViewModelAsync(includeNpu, physicalCores: 12, logicalThreads: 24);
            var window = new MainWindow(vm)
            {
                ShowActivated = false,
                ShowInTaskbar = false
            };

            try
            {
                window.Show();
                window.Width = 380;
                window.Height = 320;
                window.UpdateLayout();
                StaTestHelper.FlushDispatcher();

                Assert.False(vm.IsMiniStrip);

                BentoGridView bento = Assert.Single(FindVisualChildren<BentoGridView>(window));
                // MiniStripView stays unmaterialized outside MiniStrip (< 380px) widths
                Assert.False(window.HasMaterializedMiniStrip);
                Assert.Empty(FindVisualChildren<MiniStripView>(window));
                Assert.Equal(Visibility.Visible, bento.Visibility);
                Assert.Empty(FindVisualChildren<ScrollViewer>(bento));

                BentoPackingPanel panel = Assert.Single(FindVisualChildren<BentoPackingPanel>(bento));
                Assert.False(panel.AllowMiniStrip);
                Assert.Equal(PackingDisposition.HorizontalRibbon, BentoPackingPanel.GetDisposition(panel));

                List<Border> visibleTiles = panel.Children.OfType<Border>()
                    .Where(b => b.Visibility == Visibility.Visible)
                    .ToList();

                Assert.Equal(includeNpu ? 7 : 6, visibleTiles.Count);
                AssertPackingAndNoClipping(panel, visibleTiles, includeNpu);
            }
            finally
            {
                window.Close();
            }
        });
    }

    [Fact]
    public void BentoPackingPanel_ZeroSizedContainer_CollapsesToZeroAndPositiveInfinityStillMeasures()
    {
        StaTestHelper.Run(() =>
        {
            var panel = new BentoPackingPanel { IncludeNpu = true };
            foreach (DashboardTileId tileId in Enum.GetValues<DashboardTileId>())
            {
                var child = new Border();
                BentoPackingPanel.SetTileId(child, tileId);
                panel.Children.Add(child);
            }

            var host = new Grid
            {
                Width = 0.0,
                Height = 0.0
            };
            host.Children.Add(panel);

            host.Measure(new Size(0.0, 0.0));
            host.Arrange(new Rect(0.0, 0.0, 0.0, 0.0));
            host.UpdateLayout();

            Assert.Equal(new Size(0.0, 0.0), panel.RenderSize);
            foreach (Border child in panel.Children.OfType<Border>())
            {
                Assert.Equal(new Size(0.0, 0.0), child.RenderSize);
            }

            // Fresh/unconstrained panel measured with PositiveInfinity computes finite fallback bounds
            var unconstrainedPanel = new BentoPackingPanel { IncludeNpu = true };
            foreach (DashboardTileId tileId in Enum.GetValues<DashboardTileId>())
            {
                var child = new Border();
                BentoPackingPanel.SetTileId(child, tileId);
                unconstrainedPanel.Children.Add(child);
            }

            unconstrainedPanel.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
            Assert.Equal(new Size(1080.0, 720.0), unconstrainedPanel.DesiredSize);
        });
    }

    [Theory]
    [InlineData(500.0, 350.0)]
    [InlineData(600.0, 480.0)]
    [InlineData(380.0, 320.0)]
    public Task BentoGridView_ThermalsPowerMicroWithTwelveSensors_ShowsCompactSummaryWithoutClipping(
        double width,
        double height)
    {
        return StaTestHelper.RunAsync(async () =>
        {
            var twelveReadings = Enumerable.Range(0, 12)
                .Select(i => new TemperatureReading($"Zone{i}", $"Sensor{i}", 40.0 + (i * 4.0)))
                .ToArray();

            var telemetry = new FakeTelemetryProvider(() =>
            {
                SystemTelemetrySnapshot snap = TelemetryFixtures.CreateSnapshot(
                    packageTempC: 84.0,
                    cpuPowerWatts: 32.0,
                    gpuAvailable: true,
                    fansAvailable: true,
                    batteryPresent: true,
                    npuAvailable: true,
                    npuPercent: 25.0,
                    physicalCoreCount: 12,
                    logicalThreadCount: 24);
                return snap with { Temperatures = twelveReadings };
            });

            using var vm = new DashboardViewModel(
                telemetry,
                new FakeProcessTelemetryProvider(),
                new InMemorySettingsStore(),
                autoStartPolling: false);

            await vm.SampleOnceAsync();
            Assert.Equal(12, vm.Temperatures.Count);

            var view = new BentoGridView { DataContext = vm };
            HostAndLayout(view, width, height);

            BentoPackingPanel panel = Assert.Single(FindVisualChildren<BentoPackingPanel>(view));
            Border thermalsTile = panel.Children.OfType<Border>()
                .Single(b => BentoPackingPanel.GetTileId(b) == DashboardTileId.ThermalsPower);

            Assert.Equal(TileDensityTier.Micro, BentoPackingPanel.GetDensityTier(thermalsTile));
            Assert.True(thermalsTile.DesiredSize.Width <= thermalsTile.RenderSize.Width + thermalsTile.Margin.Left + thermalsTile.Margin.Right + 0.5);
            Assert.True(thermalsTile.DesiredSize.Height <= thermalsTile.RenderSize.Height + thermalsTile.Margin.Top + thermalsTile.Margin.Bottom + 0.5);

            // Multi-row ItemsControl container must collapse in Micro tier while the compact thermal summary bar + PeakTemp + MicroWatt stay visible
            ItemsControl sensorList = FindVisualChildren<ItemsControl>(thermalsTile)
                .First(ic => ReferenceEquals(ic.ItemsSource, vm.Temperatures));
            var sensorContainer = Assert.IsType<Grid>(sensorList.Parent);
            Assert.Equal(Visibility.Collapsed, sensorContainer.Visibility);
            Assert.False(sensorList.IsVisible);

            Grid? microTrack = FindVisualChildren<Grid>(thermalsTile).FirstOrDefault(g => g.Name == "ThermalMicroTrack");
            Assert.NotNull(microTrack);
            Assert.True(microTrack.IsVisible || microTrack.Visibility == Visibility.Visible);
            Assert.True(microTrack.ActualWidth > 0.0 && microTrack.ActualHeight > 0.0);

            List<TextBlock> texts = FindVisualChildren<TextBlock>(thermalsTile).ToList();
            TextBlock peakText = texts.First(tb => tb.Text == vm.PeakTempText);
            TextBlock microWattText = texts.First(tb => tb.Text == vm.ThermalsPowerMicroWattText);
            Assert.Equal(Visibility.Visible, peakText.Visibility);
            Assert.Equal(Visibility.Visible, microWattText.Visibility);

            for (int i = 0; i < 12; i++)
            {
                Assert.Contains($"Sensor{i}", vm.ThermalsPowerTileTooltip);
            }
        });
    }

    [Theory]
    [InlineData(500.0, 374.0)]
    [InlineData(500.0, 376.0)]
    public Task MainWindow_BoundaryHeightsAround374And376_KeepViewModelAndPanelDispositionSynchronized(
        double width,
        double height)
    {
        return StaTestHelper.RunAsync(async () =>
        {
            using DashboardViewModel vm = await CreateSampledViewModelAsync(includeNpu: true, physicalCores: 12, logicalThreads: 24);
            var window = new MainWindow(vm)
            {
                ShowActivated = false,
                ShowInTaskbar = false
            };

            try
            {
                window.Show();
                window.Width = width;
                window.Height = height;
                window.UpdateLayout();
                StaTestHelper.FlushDispatcher();
                window.UpdateLayout();

                BentoGridView bento = Assert.Single(FindVisualChildren<BentoGridView>(window));
                BentoPackingPanel panel = Assert.Single(FindVisualChildren<BentoPackingPanel>(bento));
                PackingDisposition panelDisposition = BentoPackingPanel.GetDisposition(panel);

                Assert.True(
                    panelDisposition is PackingDisposition.HorizontalRibbon or PackingDisposition.TopAnchored,
                    $"Unexpected disposition {panelDisposition} at {width}x{height}");
                Assert.Equal(panelDisposition, vm.LayoutDisposition);
                Assert.Equal(panelDisposition, vm.CurrentPackingPlan.Disposition);
            }
            finally
            {
                window.Close();
            }
        });
    }

    [Fact]
    public Task BentoGridView_AdaptiveDensityTiers_TransitionFullCompactMicroAndPreserveTooltips()
    {
        return StaTestHelper.RunAsync(async () =>
        {
            using DashboardViewModel vm = await CreateSampledViewModelAsync(includeNpu: true, physicalCores: 12, logicalThreads: 24);

            // Wide 1440x900 -> Full tier tiles
            var view = new BentoGridView { DataContext = vm };
            HostAndLayout(view, 1440, 900);
            BentoPackingPanel panel = Assert.Single(FindVisualChildren<BentoPackingPanel>(view));
            Border cpuTile = panel.Children.OfType<Border>().Single(b => BentoPackingPanel.GetTileId(b) == DashboardTileId.Cpu);
            Border npuTile = panel.Children.OfType<Border>().Single(b => BentoPackingPanel.GetTileId(b) == DashboardTileId.Npu);
            Assert.Equal(TileDensityTier.Full, BentoPackingPanel.GetDensityTier(cpuTile));

            // Tall 500x800 -> Compact tier on smaller tiles (e.g. Npu 220x~169)
            HostAndLayout(view, 500, 800);
            Assert.Equal(TileDensityTier.Compact, BentoPackingPanel.GetDensityTier(npuTile));

            // Short-wide 1200x310 -> Micro tier on narrow ribbon tiles, with secondary labels collapsed and tooltips non-empty
            HostAndLayout(view, 1200, 310);
            Assert.Equal(TileDensityTier.Micro, BentoPackingPanel.GetDensityTier(npuTile));
            TextBlock? neuralSubtitle = FindVisualChildren<TextBlock>(npuTile).FirstOrDefault(tb => tb.Text == "Neural Compute Engine");
            Assert.NotNull(neuralSubtitle);
            Assert.Equal(Visibility.Collapsed, neuralSubtitle.Visibility);

            foreach (Border tile in panel.Children.OfType<Border>().Where(b => b.Visibility == Visibility.Visible))
            {
                Assert.False(string.IsNullOrWhiteSpace(tile.ToolTip as string));
            }
        });
    }

    [Fact]
    public Task ThermalsPowerTile_RendersSensorsWattageAndEmptyFallbackCleanly()
    {
        return StaTestHelper.RunAsync(async () =>
        {
            bool hasSensors = true;
            var telemetry = new FakeTelemetryProvider(() =>
                TelemetryFixtures.CreateSnapshot(
                    packageTempC: hasSensors ? 68.0 : null,
                    cpuPowerWatts: hasSensors ? 28.5 : null,
                    gpuAvailable: hasSensors,
                    fansAvailable: hasSensors,
                    batteryPresent: hasSensors));

            using var vm = new DashboardViewModel(
                telemetry,
                new FakeProcessTelemetryProvider(),
                new InMemorySettingsStore(),
                autoStartPolling: false);

            await vm.SampleOnceAsync();

            var view = new BentoGridView { DataContext = vm };
            HostAndLayout(view, 1440, 900);

            BentoPackingPanel panel = Assert.Single(FindVisualChildren<BentoPackingPanel>(view));
            Border thermalsTile = panel.Children.OfType<Border>()
                .Single(b => BentoPackingPanel.GetTileId(b) == DashboardTileId.ThermalsPower);

            List<TextBlock> texts = FindVisualChildren<TextBlock>(thermalsTile).ToList();
            Assert.Contains(texts, tb => tb.Text == "THERMALS & POWER" && tb.Visibility == Visibility.Visible);
            Assert.Contains(texts, tb => tb.Text == vm.PeakTempText);
            Assert.Contains(texts, tb => tb.Text == vm.PowerCpuText);
            Assert.Contains(texts, tb => tb.Text == vm.PowerGpuText);
            Assert.Contains(texts, tb => tb.Text == vm.PowerTotalText);

            TextBlock fallbackText = texts.Single(tb => tb.Text == "No thermal sensors exposed (—)");
            Assert.Equal(Visibility.Collapsed, fallbackText.Visibility);

            // Switch to missing thermal sensors and re-verify fallback visibility
            hasSensors = false;
            await vm.SampleOnceAsync();
            StaTestHelper.FlushDispatcher();
            view.UpdateLayout();

            Assert.False(vm.HasTemperatures);
            Assert.Equal(Visibility.Visible, fallbackText.Visibility);
        });
    }

    [Fact]
    public Task CoreMatrixControl_SiliconDieHeatmapAndPhysicalLogicalToggle_RendersCellsAndColorsAccurately()
    {
        return StaTestHelper.RunAsync(async () =>
        {
            var telemetry = new FakeTelemetryProvider(() =>
            {
                // Craft 24 threads so 12 physical cores span idle (0%), cyan (40%), amber (72%), and peak coral (100%)
                var threads = new CoreSample[24];
                double[] targetLoads = [0.0, 20.0, 40.0, 55.0, 72.0, 85.0, 100.0, 10.0, 35.0, 60.0, 80.0, 95.0];
                for (int c = 0; c < 12; c++)
                {
                    double load = targetLoads[c];
                    threads[c * 2] = new CoreSample(c * 2, $"T{c * 2}", load, 4200.0 + c * 25.0, 52.0 + c);
                    threads[(c * 2) + 1] = new CoreSample((c * 2) + 1, $"T{(c * 2) + 1}", load, 4200.0 + c * 25.0, 52.0 + c);
                }

                IReadOnlyList<CoreSample> physical = CoreAggregator.AggregatePhysicalCores(threads, 12);
                SystemTelemetrySnapshot baseSnap = TelemetryFixtures.CreateSnapshot(physicalCoreCount: 12, logicalThreadCount: 24);
                return baseSnap with
                {
                    Cpu = baseSnap.Cpu with
                    {
                        PhysicalCores = physical,
                        LogicalThreads = threads
                    }
                };
            });

            using var vm = new DashboardViewModel(
                telemetry,
                new FakeProcessTelemetryProvider(),
                new InMemorySettingsStore(new AppSettings { CoreDisplayMode = CoreDisplayMode.Physical }),
                autoStartPolling: false);

            await vm.SampleOnceAsync();
            Assert.Equal(12, vm.CoreTiles.Count);

            var matrix = new CoreMatrixControl
            {
                Cores = vm.CoreTiles,
                CoreDisplayMode = vm.CoreDisplayMode,
                SetDisplayModeCommand = vm.SetCoreDisplayModeCommand,
                SummaryText = "SILICON DIE",
                IsSpectrumMode = false,
                Width = 480,
                Height = 320
            };

            HostAndLayout(matrix, 480, 320);

            Assert.True(matrix.ComputedColumns * matrix.ComputedRows >= 12);
            CoreHeatmapCanvas surface = matrix.HeatmapSurface;
            Assert.NotNull(surface);
            IReadOnlyList<CoreHeatmapCellLayout> cells = surface.RenderedCells;
            Assert.Equal(12, cells.Count);

            for (int i = 0; i < cells.Count; i++)
            {
                CoreHeatmapCellLayout cell = cells[i];
                CoreTileViewModel tile = vm.CoreTiles[i];
                Assert.True(cell.Bounds.Width > 0.0 && cell.Bounds.Height > 0.0);

                HeatmapCellVisual expectedVisual = SiliconDieHeatmapMapper.Map(tile.LoadPercent);
                Color expectedColor = ObsidianBrushes.ForRgb(expectedVisual.FillColor).Color;
                Color actualColor = ObsidianBrushes.ForRgb(cell.Visual.FillColor).Color;
                Assert.Equal(expectedColor, actualColor);

                Assert.Equal(tile.Label, cell.Label);
                Assert.Equal(tile.LoadText, cell.LoadText);
                Assert.Contains(tile.Label, cell.TooltipText);
                Assert.Contains("Clock:", cell.TooltipText);
                Assert.Contains("Temp:", cell.TooltipText);

                // Direct hit-testing must resolve the exact cell at its geometric center
                var center = new Point(cell.Bounds.X + (cell.Bounds.Width * 0.5), cell.Bounds.Y + (cell.Bounds.Height * 0.5));
                CoreHeatmapCellLayout? hit = surface.HitTestCell(center);
                Assert.NotNull(hit);
                Assert.Equal(tile.Label, hit!.Value.Label);
            }

            // Toggle to Logical Threads (24 cells) via SetDisplayModeCommand
            matrix.SetDisplayModeCommand!.Execute(CoreDisplayMode.Logical);
            matrix.CoreDisplayMode = vm.CoreDisplayMode;
            StaTestHelper.FlushDispatcher();
            matrix.UpdateLayout();
            surface.RebuildLayout(surface.ActualWidth, surface.ActualHeight);

            Assert.Equal(24, vm.CoreTiles.Count);
            Assert.True(matrix.ComputedColumns * matrix.ComputedRows >= 24);
            IReadOnlyList<CoreHeatmapCellLayout> logicalCells = surface.RenderedCells;
            Assert.Equal(24, logicalCells.Count);
            Assert.All(logicalCells, c => Assert.True(c.Bounds.Width > 0.0 && c.Bounds.Height > 0.0));
        });
    }

    [Fact]
    public Task MainWindow_DataBindingIntegrity_HasZeroTraceWarningsAcrossAllTransitions()
    {
        return StaTestHelper.RunAsync(async () =>
        {
            var bindingErrors = new List<string>();
            var listener = new CaptureTraceListener(bindingErrors);
            SourceLevels previousLevel = PresentationTraceSources.DataBindingSource.Switch.Level;
            PresentationTraceSources.DataBindingSource.Switch.Level = SourceLevels.Warning;
            PresentationTraceSources.DataBindingSource.Listeners.Add(listener);

            bool npuAvailable = false;
            var telemetry = new FakeTelemetryProvider(() =>
                TelemetryFixtures.CreateSnapshot(
                    npuAvailable: npuAvailable,
                    npuPercent: npuAvailable ? 44.0 : null,
                    physicalCoreCount: 12,
                    logicalThreadCount: 24));

            using var vm = new DashboardViewModel(
                telemetry,
                new FakeProcessTelemetryProvider(),
                new InMemorySettingsStore(new AppSettings { WindowWidth = 1440, WindowHeight = 900 }),
                autoStartPolling: false);

            await vm.SampleOnceAsync();

            var window = new MainWindow(vm)
            {
                ShowActivated = false,
                ShowInTaskbar = false
            };

            try
            {
                window.Show();

                (double W, double H)[] steps =
                [
                    (1440, 900),
                    (1080, 1080),
                    (500, 800),
                    (1200, 310),
                    (380, 320),
                    (360, 680),
                    (240, 320)
                ];

                foreach ((double w, double h) in steps)
                {
                    window.Width = w;
                    window.Height = h;
                    window.UpdateLayout();
                    StaTestHelper.FlushDispatcher();
                }

                // Toggle NPU and Physical/Logical mode while live
                npuAvailable = true;
                await vm.SampleOnceAsync();
                vm.SetCoreDisplayModeCommand.Execute(CoreDisplayMode.Logical);
                window.UpdateLayout();
                StaTestHelper.FlushDispatcher();

                npuAvailable = false;
                await vm.SampleOnceAsync();
                vm.SetCoreDisplayModeCommand.Execute(CoreDisplayMode.Physical);
                window.UpdateLayout();
                StaTestHelper.FlushDispatcher();

                Assert.Empty(bindingErrors);
            }
            finally
            {
                window.Close();
                PresentationTraceSources.DataBindingSource.Listeners.Remove(listener);
                PresentationTraceSources.DataBindingSource.Switch.Level = previousLevel;
            }
        });
    }

    private static async Task<DashboardViewModel> CreateSampledViewModelAsync(
        bool includeNpu,
        int physicalCores = 4,
        int logicalThreads = 8)
    {
        var telemetry = new FakeTelemetryProvider(() =>
            TelemetryFixtures.CreateSnapshot(
                npuAvailable: includeNpu,
                npuPercent: includeNpu ? 38.0 : null,
                physicalCoreCount: physicalCores,
                logicalThreadCount: logicalThreads));

        var vm = new DashboardViewModel(
            telemetry,
            new FakeProcessTelemetryProvider(),
            new InMemorySettingsStore(),
            autoStartPolling: false);

        await vm.SampleOnceAsync();
        return vm;
    }

    private static void HostAndLayout(FrameworkElement element, double width, double height)
    {
        element.Width = width;
        element.Height = height;
        element.Measure(new Size(width, height));
        element.Arrange(new Rect(0, 0, width, height));
        element.UpdateLayout();
        StaTestHelper.FlushDispatcher();
        element.Measure(new Size(width, height));
        element.Arrange(new Rect(0, 0, width, height));
        element.UpdateLayout();
    }

    private static void AssertPackingAndNoClipping(
        BentoPackingPanel panel,
        IReadOnlyList<Border> visibleTiles,
        bool includeNpu)
    {
        double panelW = panel.ActualWidth;
        double panelH = panel.ActualHeight;
        Assert.True(panelW > 0.0 && panelH > 0.0);

        BentoPackingPlan expectedPlan = BentoGridPackingSolver.Solve(panelW, panelH, includeNpu, panel.AllowMiniStrip);
        var rects = new List<Rect>(visibleTiles.Count);
        double areaSum = 0.0;

        foreach (Border tile in visibleTiles)
        {
            DashboardTileId tileId = BentoPackingPanel.GetTileId(tile);
            TilePlacement expected = expectedPlan.Placements.Single(p => p.TileId == tileId);

            // Tile must match solver tier and stay non-empty with zero clipping (DesiredSize <= allocated slot)
            Assert.Equal(expected.DensityTier, BentoPackingPanel.GetDensityTier(tile));
            Assert.False(string.IsNullOrWhiteSpace(tile.ToolTip as string), $"{tileId} tooltip is empty");

            Point origin = tile.TranslatePoint(new Point(0, 0), panel);
            Thickness margin = tile.Margin;
            var rect = new Rect(
                origin.X - margin.Left,
                origin.Y - margin.Top,
                tile.ActualWidth + margin.Left + margin.Right,
                tile.ActualHeight + margin.Top + margin.Bottom);

            Assert.True(rect.Width > 0.0 && rect.Height > 0.0);
            Assert.InRange(rect.X, -0.5, panelW);
            Assert.InRange(rect.Y, -0.5, panelH);
            Assert.True(rect.Right <= panelW + 0.5, $"{tileId} exceeds panel width ({rect.Right} > {panelW})");
            Assert.True(rect.Bottom <= panelH + 0.5, $"{tileId} exceeds panel height ({rect.Bottom} > {panelH})");

            Assert.True(
                tile.DesiredSize.Width <= rect.Width + 0.5,
                $"{tileId} clipped horizontally at {panelW}x{panelH}: Desired={tile.DesiredSize.Width:F2}, Slot={rect.Width:F2}");
            Assert.True(
                tile.DesiredSize.Height <= rect.Height + 0.5,
                $"{tileId} clipped vertically at {panelW}x{panelH}: Desired={tile.DesiredSize.Height:F2}, Slot={rect.Height:F2}");

            areaSum += rect.Width * rect.Height;
            rects.Add(rect);
        }

        // Zero pairwise overlap across arranged tiles
        for (int i = 0; i < rects.Count; i++)
        {
            for (int j = i + 1; j < rects.Count; j++)
            {
                Rect intersection = Rect.Intersect(rects[i], rects[j]);
                double area = intersection.IsEmpty ? 0.0 : intersection.Width * intersection.Height;
                Assert.True(area <= 1e-2, $"Visual tile overlap detected ({area:F4}) at {panelW}x{panelH}");
            }
        }

        // 100% viewport area coverage
        Assert.True(
            Math.Abs(areaSum - (panelW * panelH)) <= 1.0,
            $"Visual tile area sum ({areaSum:F2}) != panel area ({panelW * panelH:F2})");
    }

    private static List<Border> GetItemBorders(ItemsControl itemsControl)
    {
        var borders = new List<Border>();
        for (int i = 0; i < itemsControl.Items.Count; i++)
        {
            if (itemsControl.ItemContainerGenerator.ContainerFromIndex(i) is ContentPresenter presenter)
            {
                Border? border = FindVisualChildren<Border>(presenter).FirstOrDefault();
                if (border is not null)
                {
                    borders.Add(border);
                }
            }
        }

        return borders;
    }

    private static IEnumerable<T> FindVisualChildren<T>(DependencyObject root) where T : DependencyObject
    {
        int count = VisualTreeHelper.GetChildrenCount(root);
        for (int i = 0; i < count; i++)
        {
            DependencyObject child = VisualTreeHelper.GetChild(root, i);
            if (child is T typed)
            {
                yield return typed;
            }

            foreach (T nested in FindVisualChildren<T>(child))
            {
                yield return nested;
            }
        }
    }

    private sealed class CaptureTraceListener : TraceListener
    {
        private readonly List<string> _messages;

        public CaptureTraceListener(List<string> messages)
        {
            _messages = messages;
        }

        public override void Write(string? message)
        {
            if (!string.IsNullOrWhiteSpace(message))
            {
                _messages.Add(message);
            }
        }

        public override void WriteLine(string? message)
        {
            if (!string.IsNullOrWhiteSpace(message))
            {
                _messages.Add(message);
            }
        }
    }
}
