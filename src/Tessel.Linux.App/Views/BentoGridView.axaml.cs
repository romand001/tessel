using Avalonia.Controls;
using Tessel.App.ViewModels;

namespace Tessel.Linux.App.Views;

/// <summary>
/// Zero-scroll adaptive Bento dashboard view driven by <see cref="Controls.BentoPackingPanel"/>.
/// </summary>
public partial class BentoGridView : UserControl
{
    public BentoGridView()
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
