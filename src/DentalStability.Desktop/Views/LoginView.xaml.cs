using System.Windows.Controls;
using DentalStability.Desktop.ViewModels;

namespace DentalStability.Desktop.Views;

public partial class LoginView : UserControl
{
    public LoginView()
    {
        InitializeComponent();
    }

    private void OnPasswordChanged(object sender, System.Windows.RoutedEventArgs e)
    {
        if (DataContext is LoginViewModel vm)
            vm.Password = PwdBox.Password;
    }
}
