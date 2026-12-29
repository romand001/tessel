using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Resources;
using Tessel.App.Controls;
using Tessel.App.ViewModels;
using Tessel.App.Views;
using Tessel.Core;

namespace Tessel.App.Tests;

/// <summary>
/// STA WPF tests verifying Obsidian theme loading, custom controls rendering/layout,
/// responsive breakpoint transitions on <see cref="MainWindow"/>, and modal keyboard routing.
/// </summary>
public sealed class WpfThemeAndLayoutTests
{
    [Fact]
    public void ObsidianTheme_LoadsPaletteBrushesAndStylesFromPackUri()
    {
        StaTestHelper.Run(() =>
        {
            var dict = new ResourceDictionary
            {
                Source = new Uri("pack://application:,,,/Tessel;component/Themes/ObsidianTheme.xaml", UriKind.Absolute)
            };

            Assert.IsAssignableFrom<SolidColorBrush>(dict["CanvasBrush"]);
            Assert.IsAssignableFrom<SolidColorBrush>(dict["CardSurfaceBrush"]);
            Assert.IsAssignableFrom<SolidColorBrush>(dict["SeverityNominalBrush"]);
            Assert.IsAssignableFrom<SolidColorBrush>(dict["SeverityWarmBrush"]);
            Assert.IsAssignableFrom<SolidColorBrush>(dict["SeverityHotBrush"]);
            Assert.IsType<Style>(dict["BentoCardStyle"]);
            Assert.IsType<Style>(dict["MiniStripRowStyle"]);
            Assert.IsType<Style>(dict["ObsidianTextBoxStyle"]);
        });
    }

    [Fact]
    public void CustomControls_MeasureArrangeAndRenderWithNullGapsWithoutThrowing()
    {
        StaTestHelper.Run(() =>
        {
            var sparkline = new SparklineControl
            {
                Width = 180,
                Height = 40,
                Values = [12.0, 28.0, null, 65.0, 40.0, null, 85.0],
                StrokeBrush = ObsidianBrushes.Nominal,
                FillBrush = ObsidianBrushes.NominalFill,
                AutoScale = false
            };
            sparkline.Measure(new Size(180, 40));
            sparkline.Arrange(new Rect(0, 0, 180, 40));
            RenderControlToDrawing(sparkline);

            var autoScaleSparkline = new SparklineControl
            {
                Width = 160,
                Height = 36,
                Values = [1024.0, null, 2_097_152.0, 524_288.0],
                AutoScale = true,
                AutoScaleFloor = 1048576.0
            };
            autoScaleSparkline.Measure(new Size(160, 36));
            autoScaleSparkline.Arrange(new Rect(0, 0, 160, 36));
            RenderControlToDrawing(autoScaleSparkline);

            var tiles = new[]
            {
                CreateCoreTile(0, "C0", 22.0),
                CreateCoreTile(1, "C1", 74.0),
                CreateCoreTile(2, "C2", 93.0)
            };

            var matrix = new CoreMatrixControl
            {
                Width = 420,
                Height = 140,
                Cores = tiles,
                Columns = 3,
                IsSpectrumMode = false,
                CoreDisplayMode = CoreDisplayMode.Physical
            };
            matrix.Measure(new Size(420, 140));
            matrix.Arrange(new Rect(0, 0, 420, 140));
            matrix.UpdateLayout();

            var spectrum = new CoreSpectrumControl
            {
                Width = 220,
                Height = 18,
                Cores = tiles
            };
            spectrum.Measure(new Size(220, 18));
            spectrum.Arrange(new Rect(0, 0, 220, 18));
            RenderControlToDrawing(spectrum);
        });
    }

    [Fact]
    public Task MainWindow_ResizesAcrossAllBreakpointsAndTogglesMiniStripTitlebarAndViews()
    {
        return StaTestHelper.RunAsync(async () =>
        {
            var settings = new InMemorySettingsStore(new AppSettings { WindowWidth = 1200, WindowHeight = 760 });
            using var vm = new DashboardViewModel(
                new FakeTelemetryProvider(() => TelemetryFixtures.CreateSnapshot(npuAvailable: true, npuPercent: 35.0)),
                new FakeProcessTelemetryProvider(),
                settings,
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

                // Wide (>= 1080) -> Medium (680..1079) -> Compact (wide & narrow) -> MiniStrip (< 380) -> min width (240) -> widen back
                (double Width, DashboardLayoutMode ExpectedMode, int ExpectedBentoCols, bool ExpectedMiniStrip, bool ExpectedActionsVisible)[] steps =
                [
                    (1200, DashboardLayoutMode.Wide, 3, false, true),
                    (800, DashboardLayoutMode.Medium, 2, false, true),
                    (620, DashboardLayoutMode.Compact, 1, false, true),
                    (460, DashboardLayoutMode.Compact, 1, false, false),
                    (380, DashboardLayoutMode.Compact, 1, false, false),
                    (340, DashboardLayoutMode.MiniStrip, 1, true, false),
                    (240, DashboardLayoutMode.MiniStrip, 1, true, false),
                    (460, DashboardLayoutMode.Compact, 1, false, false),
                    (800, DashboardLayoutMode.Medium, 2, false, true)
                ];

                foreach ((double width, DashboardLayoutMode expectedMode, int expectedCols, bool expectedMini, bool expectedActionsVisible) in steps)
                {
                    window.Width = width;
                    window.Height = 720;
                    window.UpdateLayout();
                    StaTestHelper.FlushDispatcher();

                    // Headless CI VMs (e.g., 1024x768) clamp HWND width via WM_GETMINMAXINFO; apply logical viewport width if OS-clamped
                    if (Math.Abs(window.ActualWidth - width) > 1.0)
                    {
                        vm.UpdateViewportSize(width, Math.Max(1.0, 720.0 - 34.0));
                        window.UpdateLayout();
                        StaTestHelper.FlushDispatcher();
                    }

                    Assert.Equal(expectedMode, vm.LayoutMode);
                    Assert.Equal(expectedCols, vm.BentoColumns);
                    Assert.Equal(expectedMini, vm.IsMiniStrip);

                    BentoGridView? bento = FindLogicalChild<BentoGridView>(window);
                    MiniStripView? mini = FindLogicalChild<MiniStripView>(window);
                    TesselLogoMark? logoMark = FindLogicalChild<TesselLogoMark>(window);
                    TextBlock? wordmarkText = FindLogicalChildren<TextBlock>(window)
                        .FirstOrDefault(tb => tb.Text == "TESSEL");
                    Button? ctrlNBadge = FindLogicalChildren<Button>(window)
                        .FirstOrDefault(b => Equals(b.ToolTip, "Open Device Selector (Ctrl+N)"));
                    Button? ctrlPBadge = FindLogicalChildren<Button>(window)
                        .FirstOrDefault(b => Equals(b.ToolTip, "Open Process Picker (Ctrl+P)"));
                    Button? minimizeButton = FindLogicalChildren<Button>(window)
                        .FirstOrDefault(b => Equals(b.ToolTip, "Minimize"));
                    Button? maximizeButton = FindLogicalChildren<Button>(window)
                        .FirstOrDefault(b => Equals(b.ToolTip, "Maximize / Restore"));
                    Button? closeButton = FindLogicalChildren<Button>(window)
                        .FirstOrDefault(b => Equals(b.ToolTip, "Close"));

                    Assert.Equal("Tessel", window.Title);
                    Assert.NotNull(window.Icon);
                    Assert.NotNull(bento);
                    Assert.NotNull(mini);
                    Assert.NotNull(logoMark);
                    Assert.NotNull(wordmarkText);
                    Assert.NotNull(ctrlNBadge);
                    Assert.NotNull(ctrlPBadge);
                    Assert.NotNull(minimizeButton);
                    Assert.NotNull(maximizeButton);
                    Assert.NotNull(closeButton);

                    Assert.Equal(16.0, logoMark.Width);
                    Assert.Equal(16.0, logoMark.Height);
                    if (!expectedMini)
                    {
                        Assert.Equal(16.0, logoMark.ActualWidth);
                        Assert.Equal(16.0, logoMark.ActualHeight);
                    }

                    Assert.Equal(expectedMini ? Visibility.Collapsed : Visibility.Visible, bento.Visibility);
                    Assert.Equal(expectedMini ? Visibility.Visible : Visibility.Collapsed, mini.Visibility);
                    Assert.Equal(expectedMini ? Visibility.Collapsed : Visibility.Visible, ((FrameworkElement)wordmarkText.Parent).Visibility);
                    Assert.Equal(expectedActionsVisible ? Visibility.Visible : Visibility.Collapsed, ctrlNBadge.Visibility);
                    Assert.Equal(expectedActionsVisible ? Visibility.Visible : Visibility.Collapsed, ctrlPBadge.Visibility);

                    // Window caption buttons must always remain visible and unclipped inside window bounds
                    AssertCaptionButtonsUnclipped(window, minimizeButton, maximizeButton, closeButton, width);
                }
            }
            finally
            {
                window.Close();
            }
        });
    }

    [Theory]
    [InlineData(440.0)]
    [InlineData(300.0)]
    public Task MainWindow_NarrowStartup_HidesDevicesAndProcessesWithoutClippingCaptionsAndRestoresOnWiden(double initialWidth)
    {
        return StaTestHelper.RunAsync(async () =>
        {
            var settings = new InMemorySettingsStore(new AppSettings { WindowWidth = initialWidth, WindowHeight = 720 });
            using var vm = new DashboardViewModel(
                new FakeTelemetryProvider(() => TelemetryFixtures.CreateSnapshot()),
                new FakeProcessTelemetryProvider(),
                settings,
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
                window.UpdateLayout();
                StaTestHelper.FlushDispatcher();

                Button? ctrlNBadge = FindLogicalChildren<Button>(window)
                    .FirstOrDefault(b => Equals(b.ToolTip, "Open Device Selector (Ctrl+N)"));
                Button? ctrlPBadge = FindLogicalChildren<Button>(window)
                    .FirstOrDefault(b => Equals(b.ToolTip, "Open Process Picker (Ctrl+P)"));
                Button? minimizeButton = FindLogicalChildren<Button>(window)
                    .FirstOrDefault(b => Equals(b.ToolTip, "Minimize"));
                Button? maximizeButton = FindLogicalChildren<Button>(window)
                    .FirstOrDefault(b => Equals(b.ToolTip, "Maximize / Restore"));
                Button? closeButton = FindLogicalChildren<Button>(window)
                    .FirstOrDefault(b => Equals(b.ToolTip, "Close"));

                Assert.NotNull(ctrlNBadge);
                Assert.NotNull(ctrlPBadge);
                Assert.NotNull(minimizeButton);
                Assert.NotNull(maximizeButton);
                Assert.NotNull(closeButton);

                // Starting narrow must immediately hide Devices & Processes while keeping Min/Max/Close unclipped
                Assert.Equal(Visibility.Collapsed, ctrlNBadge.Visibility);
                Assert.Equal(Visibility.Collapsed, ctrlPBadge.Visibility);
                AssertCaptionButtonsUnclipped(window, minimizeButton, maximizeButton, closeButton, initialWidth);

                // Even while the titlebar buttons are hidden, Device Selector and Process Picker remain reachable
                window.Workspace.OpenDeviceSelector();
                Assert.True(window.Workspace.IsDeviceSelectorOpen);
                window.Workspace.CloseActiveModal();
                Assert.False(window.Workspace.IsDeviceSelectorOpen);

                await window.Workspace.OpenProcessPickerAsync();
                Assert.True(window.Workspace.IsPickerOpen);
                window.Workspace.CloseActiveModal();
                Assert.False(window.Workspace.IsPickerOpen);

                // Widening to narrow Compact (440px) keeps buttons hidden; widening to 760px reveals both
                window.Width = 440.0;
                window.UpdateLayout();
                StaTestHelper.FlushDispatcher();
                Assert.Equal(Visibility.Collapsed, ctrlNBadge.Visibility);
                Assert.Equal(Visibility.Collapsed, ctrlPBadge.Visibility);
                AssertCaptionButtonsUnclipped(window, minimizeButton, maximizeButton, closeButton, 440.0);

                window.Width = 760.0;
                window.UpdateLayout();
                StaTestHelper.FlushDispatcher();
                Assert.Equal(Visibility.Visible, ctrlNBadge.Visibility);
                Assert.Equal(Visibility.Visible, ctrlPBadge.Visibility);
                AssertCaptionButtonsUnclipped(window, minimizeButton, maximizeButton, closeButton, 760.0);

                // Shrinking back down hides Devices & Processes again without clipping caption buttons
                window.Width = 440.0;
                window.UpdateLayout();
                StaTestHelper.FlushDispatcher();
                Assert.Equal(Visibility.Collapsed, ctrlNBadge.Visibility);
                Assert.Equal(Visibility.Collapsed, ctrlPBadge.Visibility);
                AssertCaptionButtonsUnclipped(window, minimizeButton, maximizeButton, closeButton, 440.0);
            }
            finally
            {
                window.Close();
            }
        });
    }

    [Fact]
    public void TesselIcon_EmbeddedResourceContainsAllSixFramesAndTesselLogoMarkRenders()
    {
        StaTestHelper.Run(() =>
        {
            var iconUri = new Uri("pack://application:,,,/Tessel;component/Assets/Tessel.ico", UriKind.Absolute);
            StreamResourceInfo? resourceInfo = Application.GetResourceStream(iconUri);
            Assert.NotNull(resourceInfo);

            byte[] icoBytes;
            using (Stream stream = resourceInfo.Stream)
            using (var ms = new MemoryStream())
            {
                stream.CopyTo(ms);
                icoBytes = ms.ToArray();
            }

            Assert.True(icoBytes.Length > 6 + (6 * 16));

            // Parse ICONDIR
            ushort reserved = BitConverter.ToUInt16(icoBytes, 0);
            ushort type = BitConverter.ToUInt16(icoBytes, 2);
            ushort count = BitConverter.ToUInt16(icoBytes, 4);
            Assert.Equal((ushort)0, reserved);
            Assert.Equal((ushort)1, type);
            Assert.Equal((ushort)6, count);

            int[] expectedSizes = [16, 24, 32, 48, 64, 256];
            var observedSizes = new List<int>(count);

            for (int i = 0; i < count; i++)
            {
                int entryOffset = 6 + (i * 16);
                int width = icoBytes[entryOffset] == 0 ? 256 : icoBytes[entryOffset];
                int height = icoBytes[entryOffset + 1] == 0 ? 256 : icoBytes[entryOffset + 1];
                ushort planes = BitConverter.ToUInt16(icoBytes, entryOffset + 4);
                ushort bitCount = BitConverter.ToUInt16(icoBytes, entryOffset + 6);
                uint bytesInRes = BitConverter.ToUInt32(icoBytes, entryOffset + 8);
                uint imageOffset = BitConverter.ToUInt32(icoBytes, entryOffset + 12);

                Assert.Equal(width, height);
                Assert.Equal((ushort)1, planes);
                Assert.Equal((ushort)32, bitCount);
                Assert.True(bytesInRes > 0);
                Assert.True(imageOffset + bytesInRes <= (uint)icoBytes.Length);
                observedSizes.Add(width);

                if (width < 256)
                {
                    uint biSize = BitConverter.ToUInt32(icoBytes, (int)imageOffset);
                    int biWidth = BitConverter.ToInt32(icoBytes, (int)imageOffset + 4);
                    int biHeight = BitConverter.ToInt32(icoBytes, (int)imageOffset + 8);
                    ushort biBitCount = BitConverter.ToUInt16(icoBytes, (int)imageOffset + 14);

                    Assert.Equal(40u, biSize);
                    Assert.Equal(width, biWidth);
                    Assert.Equal(height * 2, biHeight);
                    Assert.Equal((ushort)32, biBitCount);
                }
                else
                {
                    // 256x256 frame must be PNG-encoded
                    Assert.Equal((byte)0x89, icoBytes[imageOffset]);
                    Assert.Equal((byte)'P', icoBytes[imageOffset + 1]);
                    Assert.Equal((byte)'N', icoBytes[imageOffset + 2]);
                    Assert.Equal((byte)'G', icoBytes[imageOffset + 3]);
                }
            }

            Assert.Equal(expectedSizes, observedSizes);

            // Confirm WPF IconBitmapDecoder decodes all 6 frames cleanly
            using (var icoStream = new MemoryStream(icoBytes))
            {
                var decoder = new IconBitmapDecoder(
                    icoStream,
                    BitmapCreateOptions.PreservePixelFormat,
                    BitmapCacheOption.OnLoad);
                Assert.Equal(6, decoder.Frames.Count);
            }

            // Render TesselLogoMark control standalone
            var logo = new TesselLogoMark
            {
                Width = 16,
                Height = 16
            };
            logo.Measure(new Size(16, 16));
            logo.Arrange(new Rect(0, 0, 16, 16));
            RenderControlToDrawing(logo);
        });
    }

    [Fact]
    public Task ProcessPickerAndDetailModals_HandleKeyboardNavigationAndEscapeDismissal()
    {
        return StaTestHelper.RunAsync(async () =>
        {
            using var vm = new DashboardViewModel(
                new FakeTelemetryProvider(),
                new FakeProcessTelemetryProvider(),
                new InMemorySettingsStore(),
                autoStartPolling: false);

            var window = new MainWindow(vm);
            try
            {
                window.Width = 1000;
                window.Height = 700;
                window.Measure(new Size(1000, 700));
                window.Arrange(new Rect(0, 0, 1000, 700));
                window.UpdateLayout();

                await vm.OpenProcessPickerAsync();
                window.UpdateLayout();
                StaTestHelper.FlushDispatcher();
                Assert.True(vm.IsPickerOpen);
                Assert.Equal(4, vm.ProcessPicker.FilteredProcesses.Count);

                ProcessPickerModal? picker = FindLogicalChild<ProcessPickerModal>(window);
                Assert.NotNull(picker);

                using var source = new StubPresentationSource(window);

                // Down arrow selects second process, Up returns to first, Enter transitions to Detail
                int firstPid = vm.ProcessPicker.FilteredProcesses[0].Pid;
                int secondPid = vm.ProcessPicker.FilteredProcesses[1].Pid;

                picker.RaiseEvent(CreateKeyEvent(UIElement.PreviewKeyDownEvent, source, Key.Down));
                Assert.Equal(secondPid, vm.ProcessPicker.SelectedPid);

                picker.RaiseEvent(CreateKeyEvent(UIElement.PreviewKeyDownEvent, source, Key.Up));
                Assert.Equal(firstPid, vm.ProcessPicker.SelectedPid);

                picker.RaiseEvent(CreateKeyEvent(UIElement.PreviewKeyDownEvent, source, Key.Enter));
                StaTestHelper.FlushDispatcher();

                Assert.False(vm.IsPickerOpen);
                Assert.True(vm.IsDetailOpen);
                Assert.Equal(firstPid, vm.ProcessDetail.Pid);

                // Escape on MainWindow closes active ProcessDetailModal
                window.RaiseEvent(CreateKeyEvent(UIElement.PreviewKeyDownEvent, source, Key.Escape));
                Assert.False(vm.IsAnyModalOpen);
            }
            finally
            {
                window.Close();
            }
        });
    }

    private static void AssertCaptionButtonsUnclipped(
        MainWindow window,
        Button minimizeButton,
        Button maximizeButton,
        Button closeButton,
        double width)
    {
        foreach (Button captionButton in new[] { minimizeButton, maximizeButton, closeButton })
        {
            Assert.Equal(Visibility.Visible, captionButton.Visibility);
            Assert.Equal(captionButton.Width, captionButton.ActualWidth, 1);
            Point topLeft = captionButton.TranslatePoint(new Point(0, 0), window);
            Point topRight = captionButton.TranslatePoint(new Point(captionButton.ActualWidth, 0), window);
            Assert.True(topLeft.X >= 0, $"Caption button '{captionButton.ToolTip}' clipped on left at width={width}");
            Assert.True(topRight.X <= window.ActualWidth + 0.5, $"Caption button '{captionButton.ToolTip}' clipped on right ({topRight.X} > {window.ActualWidth}) at width={width}");
        }
    }

    private static CoreTileViewModel CreateCoreTile(int index, string label, double load)
    {
        var tile = new CoreTileViewModel();
        tile.Update(new CoreSample(index, label, load, 4100.0, 62.0), [load * 0.5, load]);
        return tile;
    }

    private static void RenderControlToDrawing(FrameworkElement element)
    {
        var dv = new DrawingVisual();
        using DrawingContext dc = dv.RenderOpen();
        element.Arrange(new Rect(0, 0, element.Width, element.Height));
        var brush = new VisualBrush(element);
        dc.DrawRectangle(brush, null, new Rect(0, 0, element.Width, element.Height));
    }

    private static KeyEventArgs CreateKeyEvent(RoutedEvent routedEvent, PresentationSource source, Key key)
    {
        return new KeyEventArgs(Keyboard.PrimaryDevice, source, 0, key)
        {
            RoutedEvent = routedEvent
        };
    }

    private static T? FindLogicalChild<T>(DependencyObject root) where T : DependencyObject
    {
        return FindLogicalChildren<T>(root).FirstOrDefault();
    }

    private static IEnumerable<T> FindLogicalChildren<T>(DependencyObject root) where T : DependencyObject
    {
        foreach (object? child in LogicalTreeHelper.GetChildren(root))
        {
            if (child is not DependencyObject dep)
            {
                continue;
            }

            if (dep is T typed)
            {
                yield return typed;
            }

            foreach (T nested in FindLogicalChildren<T>(dep))
            {
                yield return nested;
            }
        }
    }

    private sealed class StubPresentationSource : PresentationSource, IDisposable
    {
        private Visual _root;

        public StubPresentationSource(Visual root)
        {
            _root = root;
        }

        public override bool IsDisposed => false;

        public override Visual RootVisual
        {
            get => _root;
            set => _root = value;
        }

        protected override CompositionTarget GetCompositionTargetCore() => null!;

        public void Dispose()
        {
            // No unmanaged resources to release
        }
    }
}
