using System.Windows;
using System.Windows.Controls;
using BunnyApp.ViewModels;

namespace BunnyApp.Views;

public partial class AuthView : UserControl
{
    public AuthView()
    {
        InitializeComponent();
    }

    private void PasswordBox_PasswordChanged(object sender, RoutedEventArgs e)
    {
        if (DataContext is AuthViewModel viewModel && sender is PasswordBox box)
            viewModel.Password = box.Password;
    }
}
