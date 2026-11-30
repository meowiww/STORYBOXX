using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using StoryBox.Services;

namespace StoryBox.ViewModels;

public enum AuthMode
{
    Welcome,
    SignIn,
    Register
}

public sealed partial class AuthViewModel : ObservableObject
{
    private readonly IAuthService _auth;

    public AuthViewModel(IAuthService auth)
    {
        _auth = auth;
    }

    public event EventHandler? Authenticated;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsWelcome), nameof(IsSignIn), nameof(IsRegister))]
    private AuthMode _mode = AuthMode.Welcome;

    [ObservableProperty] private string _identity = string.Empty;
    [ObservableProperty] private string _registerUsername = string.Empty;
    [ObservableProperty] private string _registerEmail = string.Empty;
    [ObservableProperty] private string _password = string.Empty;
    [ObservableProperty] private string _confirmPassword = string.Empty;
    [ObservableProperty] private bool _revealPassword;
    [ObservableProperty] private bool _isBusy;
    [ObservableProperty] private string? _errorMessage;

    public bool IsWelcome => Mode == AuthMode.Welcome;
    public bool IsSignIn => Mode == AuthMode.SignIn;
    public bool IsRegister => Mode == AuthMode.Register;
    public bool HasError => !string.IsNullOrWhiteSpace(ErrorMessage);

    partial void OnErrorMessageChanged(string? value) => OnPropertyChanged(nameof(HasError));

    [RelayCommand]
    private void ShowWelcome()
    {
        Mode = AuthMode.Welcome;
        ClearForm();
    }

    [RelayCommand]
    private void ShowSignIn()
    {
        Mode = AuthMode.SignIn;
        ClearError();
    }

    [RelayCommand]
    private void ShowRegister()
    {
        Mode = AuthMode.Register;
        ClearError();
    }

    [RelayCommand]
    private void ToggleReveal() => RevealPassword = !RevealPassword;

    [RelayCommand]
    private async Task SignInAsync()
    {
        if (IsBusy) return;
        IsBusy = true;
        ClearError();
        try
        {
            var result = await _auth.SignInAsync(Identity, Password);
            if (!result.Success)
            {
                ErrorMessage = Message(result.Error);
                return;
            }

            Password = string.Empty;
            Authenticated?.Invoke(this, EventArgs.Empty);
        }
        finally
        {
            IsBusy = false;
        }
    }

    [RelayCommand]
    private async Task RegisterAsync()
    {
        if (IsBusy) return;
        IsBusy = true;
        ClearError();
        try
        {
            var result = await _auth.RegisterAsync(RegisterUsername, RegisterEmail, Password, ConfirmPassword);
            if (!result.Success)
            {
                ErrorMessage = Message(result.Error);
                return;
            }

            Password = string.Empty;
            ConfirmPassword = string.Empty;
            Authenticated?.Invoke(this, EventArgs.Empty);
        }
        finally
        {
            IsBusy = false;
        }
    }

    private void ClearForm()
    {
        Identity = string.Empty;
        RegisterUsername = string.Empty;
        RegisterEmail = string.Empty;
        Password = string.Empty;
        ConfirmPassword = string.Empty;
        ClearError();
    }

    private void ClearError() => ErrorMessage = null;

    private static string Message(AuthError error) => error switch
    {
        AuthError.EmptyFields => "Fill in every field before continuing.",
        AuthError.InvalidUsername => "Use 3–40 letters, digits, dots, underscores or hyphens for the username.",
        AuthError.InvalidEmail => "Enter a valid email address.",
        AuthError.PasswordTooShort => "The password must contain at least 8 characters.",
        AuthError.PasswordMismatch => "The passwords do not match.",
        AuthError.UsernameTaken => "That username is already used on this computer.",
        AuthError.EmailTaken => "That email is already used on this computer.",
        AuthError.InvalidCredentials => "The username/email or password is incorrect.",
        AuthError.WrongPassword => "The current password is incorrect.",
        AuthError.SamePassword => "Choose a password different from the current one.",
        AuthError.NotSignedIn => "Sign in to continue.",
        _ => "Something went wrong. Please try again."
    };
}
