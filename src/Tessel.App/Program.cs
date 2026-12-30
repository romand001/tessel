using Tessel.App.Services;
using Tessel.Core;

namespace Tessel.App;

/// <summary>
/// Explicit Windows entry point executing single-instance wake forwarding and startup profiling
/// BEFORE WPF initializes, so waking an existing instance exits in &lt; 20 ms without loading WPF.
/// </summary>
public static class Program
{
    internal static SingleInstanceCoordinator? ActiveSingleInstance { get; private set; }
    internal static Task<AppSettings>? PreloadedSettingsTask { get; private set; }
    internal static SettingsStore? PreloadedSettingsStore { get; private set; }

    [STAThread]
    public static int Main(string[] args)
    {
        StartupProfiler.MarkProcessMain();

        // Enforce per-user single-instance wake before touching PresentationFramework
        SingleInstanceCoordinator? singleInstance = null;
        if (!StartupProfiler.ShouldBypassSingleInstance(args))
        {
            singleInstance = new SingleInstanceCoordinator();
            if (!singleInstance.TryAcquirePrimary())
            {
                // Wake the running/tray-hidden primary instance and exit cleanly without starting WPF
                _ = singleInstance.SignalPrimary();
                singleInstance.Dispose();
                return 0;
            }
        }

        ActiveSingleInstance = singleInstance;

        // Overlap settings.json disk read + JSON deserialization with WPF Application initialization
        var settingsStore = new SettingsStore();
        PreloadedSettingsStore = settingsStore;
        PreloadedSettingsTask = Task.Run(() => settingsStore.Load());

        try
        {
            var app = new App();
            app.InitializeComponent();
            return app.Run();
        }
        finally
        {
            ActiveSingleInstance = null;
            singleInstance?.Dispose();
        }
    }
}
