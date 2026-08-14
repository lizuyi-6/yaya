using System.Windows.Controls;
using DentalStability.Desktop.ViewModels;

namespace DentalStability.Desktop.Views;

public partial class DataView : UserControl
{
    public DataView()
    {
        InitializeComponent();
        Loaded += async (_, _) =>
        {
            if (DataContext is DataManagementViewModel vm) await vm.InitializeAsync();
        };
    }
}
