using System.Runtime.CompilerServices;
using System.Windows;

namespace Tessel.App.Services;

/// <summary>
/// Registers Windows WPF dispatcher marshalling and live <see cref="ThemeManager"/> hooks
/// into <see cref="WorkspaceRuntimeHooks"/> automatically whenever <c>Tessel.App</c> loads.
/// </summary>
internal static class WpfRuntimeHooksRegistration
{
    [ModuleInitializer]
    internal static void Register()
    {
        WorkspaceRuntimeHooks.Register(
            dispatchToUi: static action =>
            {
                var dispatcher = Application.Current?.Dispatcher;
                if (dispatcher is not null && !dispatcher.CheckAccess())
                {
                    dispatcher.BeginInvoke(action);
                }
                else
                {
                    action();
                }
            },
            applyTheme: static (themeId, accentId) => ThemeManager.Apply(themeId, accentId));
    }
}
