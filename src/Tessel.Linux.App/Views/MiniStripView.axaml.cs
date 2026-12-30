using Avalonia.Controls;
using Tessel.App.ViewModels;

namespace Tessel.Linux.App.Views;

/// <summary>
/// Zero-scroll ultra-dense &lt; 380px Mini Strip HUD for side-monitor telemetry monitoring.
/// </summary>
public partial class MiniStripView : UserControl
{
    public MiniStripView()
    {
        InitializeComponent();
        PackingPanel.SizeChanged += (_, e) =>
        {
            if (IsVisible && e.NewSize.Width > 0.0 && e.NewSize.Height > 0.0 && DataContext is DashboardViewModel vm)
            {
                vm.UpdateContentSurfaceSize(e.NewSize.Width, e.NewSize.Height);
            }
        };
    }
}
