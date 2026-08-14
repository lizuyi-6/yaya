using System.Windows.Controls;
using DentalStability.Desktop.ViewModels;

namespace DentalStability.Desktop.Views;

public partial class DashboardView : UserControl
{
    public DashboardView()
    {
        InitializeComponent();
        Loaded += async (_, _) =>
        {
            if (DataContext is DashboardViewModel vm) await vm.RefreshAsync();
        };
    }
}
