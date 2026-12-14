using System.Windows;
using BambuMonitor.Services;

namespace BambuMonitor.Views;

public partial class SignInWindow : Window
{
    private readonly AccountSession _accounts;
    private readonly bool _adminOnly;

    public SignInWindow(AccountSession accounts, bool adminOnly)
    {
        InitializeComponent();
        _accounts = accounts;
        _adminOnly = adminOnly;
        if (adminOnly) Heading.Text = "Entrar como Admin";
        Loaded += (_, _) => Username.Focus();
    }

    private void SignIn_Click(object sender, RoutedEventArgs e)
    {
        var password = Password.Password;
        Password.Clear();
        if (_accounts.Authenticate(Username.Text, password, _adminOnly, out var error))
            DialogResult = true;
        else
        {
            Error.Text = error;
            Password.Focus();
        }
    }
}