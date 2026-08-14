using System.Windows.Controls;
using DentalStability.Desktop.ViewModels;

namespace DentalStability.Desktop.Views;

public partial class TrendsView : UserControl
{
    public TrendsView()
    {
        InitializeComponent();
        Loaded += async (_, _) =>
        {
            if (DataContext is TrendsViewModel vm) await vm.InitializeAsync();
        };
    }
}
