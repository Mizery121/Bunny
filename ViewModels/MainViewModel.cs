using BunnyApp.Models;
using BunnyApp.Mvvm;
using BunnyApp.Services;

namespace BunnyApp.ViewModels;

public class MainViewModel : ObservableObject
{
    private object? _current;

    public MainViewModel()
    {
        ShowAuth();
    }

    public object? Current
    {
        get => _current;
        private set => Set(ref _current, value);
    }

    private void ShowAuth() => Current = new AuthViewModel(OnSignedIn);

    private void OnSignedIn(User user)
    {
        AppSession.SignIn(user);
        Current = new ShellViewModel(user, OnSignedOut);
    }

    private void OnSignedOut()
    {
        AppSession.SignOut();
        ShowAuth();
    }
}
