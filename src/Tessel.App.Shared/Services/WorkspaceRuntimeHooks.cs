using Tessel.Core;

namespace Tessel.App.Services;

/// <summary>
/// Platform-agnostic runtime bridge allowing Windows WPF and Linux Avalonia desktop hosts
/// to register UI-thread marshalling and live resource-dictionary theme application while
/// preserving safe synchronous defaults for headless unit tests.
/// </summary>
public static class WorkspaceRuntimeHooks
{
    private static Action<Action> _dispatchToUi = static action => action();
    private static Func<ThemePresetId, AccentPresetId, ResolvedThemePalette> _applyTheme =
        static (themeId, accentId) => ThemeCatalog.Resolve(themeId, accentId);

    /// <summary>
    /// Gets the uppercase OS tag for the local machine pane (WINDOWS, LINUX, or MACOS).
    /// </summary>
    public static string LocalOsTag => OperatingSystem.IsLinux()
        ? "LINUX"
        : OperatingSystem.IsMacOS()
            ? "MACOS"
            : "WINDOWS";

    /// <summary>
    /// Gets the current default UI-thread dispatcher delegate.
    /// </summary>
    public static Action<Action> DispatchToUi => _dispatchToUi;

    /// <summary>
    /// Registers platform UI-thread marshalling and dynamic theme application callbacks.
    /// </summary>
    public static void Register(
        Action<Action>? dispatchToUi = null,
        Func<ThemePresetId, AccentPresetId, ResolvedThemePalette>? applyTheme = null)
    {
        if (dispatchToUi is not null)
        {
            _dispatchToUi = dispatchToUi;
        }

        if (applyTheme is not null)
        {
            _applyTheme = applyTheme;
        }
    }

    /// <summary>
    /// Applies the specified theme and accent preset via the registered UI host hook.
    /// </summary>
    public static ResolvedThemePalette ApplyTheme(ThemePresetId themeId, AccentPresetId accentId)
    {
        return _applyTheme(themeId, accentId);
    }
}
