using System.Windows.Controls;
using DentalStability.Desktop.ViewModels;

namespace DentalStability.Desktop.Views;

public partial class DevicesView : UserControl
{
    public DevicesView()
    {
        InitializeComponent();
        Loaded += async (_, _) =>
        {
            if (DataContext is DevicesViewModel vm) await vm.InitializeAsync();
        };
    }
}
