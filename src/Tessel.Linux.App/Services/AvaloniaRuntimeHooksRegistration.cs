using System.Runtime.CompilerServices;
using Avalonia.Threading;
using Tessel.App.Services;

namespace Tessel.Linux.App.Services;

/// <summary>
/// Registers Avalonia UI-thread marshalling and live <see cref="AvaloniaThemeManager"/> hooks
/// into <see cref="WorkspaceRuntimeHooks"/> automatically whenever <c>Tessel.Linux.App</c> loads.
/// </summary>
internal static class AvaloniaRuntimeHooksRegistration
{
    [ModuleInitializer]
    internal static void Register()
    {
        WorkspaceRuntimeHooks.Register(
            dispatchToUi: static action =>
            {
                if (Dispatcher.UIThread.CheckAccess())
                {
                    action();
                }
                else
                {
                    Dispatcher.UIThread.Post(action);
                }
            },
            applyTheme: static (themeId, accentId) => AvaloniaThemeManager.Apply(themeId, accentId));
    }
}
