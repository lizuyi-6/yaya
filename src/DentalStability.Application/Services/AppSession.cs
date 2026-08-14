using DentalStability.Domain;

namespace DentalStability.Application.Services;

/// <summary>Holds the signed-in user for the whole application lifetime.</summary>
public sealed class AppSession
{
    public User? CurrentUser { get; private set; }

    public void SignIn(User user)
    {
        if (!user.IsActive) throw new InvalidOperationException("User is disabled.");
        CurrentUser = user;
    }

    public void SignOut() => CurrentUser = null;

    public string CurrentUsername => CurrentUser?.Username ?? "system";
}
