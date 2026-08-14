using System.Windows.Controls;
using DentalStability.Desktop.ViewModels;

namespace DentalStability.Desktop.Views;

public partial class PatientsView : UserControl
{
    public PatientsView()
    {
        InitializeComponent();
        Loaded += async (_, _) =>
        {
            if (DataContext is PatientsViewModel vm) await vm.InitializeAsync();
        };
    }
}
