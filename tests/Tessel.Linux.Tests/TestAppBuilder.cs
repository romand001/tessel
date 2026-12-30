using Avalonia;
using Avalonia.Headless;

[assembly: AvaloniaTestApplication(typeof(Tessel.Linux.Tests.TestAppBuilder))]

namespace Tessel.Linux.Tests;

/// <summary>
/// Configures Avalonia Headless Skia rendering for deterministic CI UI layout and interaction tests
/// requiring no X11, Wayland, or Xvfb display server.
/// </summary>
public sealed class TestAppBuilder
{
    public static AppBuilder BuildAvaloniaApp() =>
        AppBuilder.Configure<Tessel.Linux.App.App>()
            .UseSkia()
            .UseHeadless(new AvaloniaHeadlessPlatformOptions
            {
                UseHeadlessDrawing = false
            });
}
