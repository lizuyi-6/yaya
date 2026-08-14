using System.Windows.Controls;
using DentalStability.Desktop.ViewModels;

namespace DentalStability.Desktop.Views;

public partial class MeasurementView : UserControl
{
    public MeasurementView()
    {
        InitializeComponent();
        Loaded += async (_, _) =>
        {
            if (DataContext is MeasurementViewModel vm) await vm.InitializeAsync();
        };
    }
}
