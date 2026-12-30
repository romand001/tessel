using Avalonia;
using Tessel.Core;

namespace Tessel.Linux.App;

internal static class Program
{
    [STAThread]
    public static void Main(string[] args)
    {
        StartupProfiler.MarkProcessMain();
        BuildAvaloniaApp().StartWithClassicDesktopLifetime(args);
    }

    public static AppBuilder BuildAvaloniaApp()
    {
        AppBuilder builder = AppBuilder.Configure<App>()
            .UsePlatformDetect()
            .WithInterFont();
#if DEBUG
        builder = builder.LogToTrace();
#endif
        return builder;
    }
}
