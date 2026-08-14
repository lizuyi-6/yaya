using DentalStability.Application.Services;
using DentalStability.Desktop.Mvvm;

namespace DentalStability.Desktop.ViewModels;

public sealed class LoginViewModel : ObservableObject
{
    private readonly IAuthService _auth;
    private readonly MainViewModel _main;
    private string _username = "admin";
    private string _password = "";
    private string? _error;
    private bool _busy;

    public LoginViewModel(IAuthService auth, MainViewModel main)
    {
        _auth = auth;
        _main = main;
        LoginCommand = new AsyncRelayCommand(LoginAsync, () => !Busy, ex => Error = ex.Message);
    }

    public string Username { get => _username; set => SetProperty(ref _username, value); }
    public string Password { get => _password; set => SetProperty(ref _password, value); }
    public string? Error { get => _error; set => SetProperty(ref _error, value); }
    public bool Busy { get => _busy; set { SetProperty(ref _busy, value); LoginCommand.RaiseCanExecuteChanged(); } }

    public AsyncRelayCommand LoginCommand { get; }

    private async Task LoginAsync()
    {
        Error = null;
        Busy = true;
        try
        {
            var result = await _auth.LoginAsync(Username, Password);
            if (!result.Success)
            {
                Error = result.Error;
                return;
            }
            Password = "";
            await _main.AfterLoginAsync();
        }
        finally
        {
            Busy = false;
        }
    }
}
