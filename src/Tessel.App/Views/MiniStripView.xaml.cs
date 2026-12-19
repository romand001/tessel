using System.Windows;
using System.Windows.Controls;
using Tessel.App.ViewModels;

namespace Tessel.App.Views;

/// <summary>
/// Zero-scroll ultra-dense &lt; 380px Mini Strip HUD for side-monitor telemetry monitoring.
/// </summary>
public partial class MiniStripView : UserControl
{
    public MiniStripView()
    {
        InitializeComponent();
    }

    private void OnPackingPanelSizeChanged(object sender, SizeChangedEventArgs e)
    {
        if (IsVisible && e.NewSize.Width > 0.0 && e.NewSize.Height > 0.0 && DataContext is DashboardViewModel vm)
        {
            vm.UpdateContentSurfaceSize(e.NewSize.Width, e.NewSize.Height);
        }
    }
}
