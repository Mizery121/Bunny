using BunnyApp.Models;

namespace BunnyApp.Services;

public static class AppSession
{
    public static User? CurrentUser { get; private set; }

    public static void SignIn(User user) => CurrentUser = user;

    public static void SignOut() => CurrentUser = null;
}
