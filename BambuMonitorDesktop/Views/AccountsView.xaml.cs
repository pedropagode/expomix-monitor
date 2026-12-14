using System.Windows;
using BambuMonitor.Services;
using Application = System.Windows.Application;
using UserControl = System.Windows.Controls.UserControl;
using SelectionChangedEventArgs = System.Windows.Controls.SelectionChangedEventArgs;

namespace BambuMonitor.Views;

public partial class AccountsView : UserControl
{
    private sealed record AccountRow(string Name, bool Admin)
    {
        public string Label => $"{Name} · {(Admin ? "Admin" : "Visualizador")}";
    }

    private readonly AccountSession _accounts;

    public AccountsView(AccountSession accounts)
    {
        _accounts = accounts;
        InitializeComponent();
        Loaded += (_, _) => { _accounts.Changed += Refresh; Refresh(); };
        Unloaded += (_, _) => _accounts.Changed -= Refresh;
    }

    private void Refresh()
    {
        CurrentAccount.Text = _accounts.DisplayName;
        AdminPanel.Visibility = _accounts.IsAdmin ? Visibility.Visible : Visibility.Collapsed;
        if (_accounts.IsAdmin)
            Names.ItemsSource = _accounts.Usernames.Select(name => new AccountRow(name, _accounts.IsAdministrator(name))).ToList();
        ClearForm();
    }

    private void ClearForm()
    {
        Names.SelectedItem = null;
        Username.IsReadOnly = false;
        Username.Clear();
        NewPassword.Clear();
        Role.SelectedIndex = 0;
        FormTitle.Text = "Novo usuário";
        PasswordLabel.Text = "Senha (mínimo de 8 caracteres)";
        SaveButton.Content = "Criar usuário";
        Feedback.Text = "";
    }

    private void New_Click(object sender, RoutedEventArgs e) { ClearForm(); Username.Focus(); }

    private void Names_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (Names.SelectedItem is not AccountRow account) return;
        Username.Text = account.Name;
        Username.IsReadOnly = true;
        Role.SelectedIndex = account.Admin ? 1 : 0;
        NewPassword.Clear();
        FormTitle.Text = $"Editar {account.Name}";
        PasswordLabel.Text = "Nova senha (opcional)";
        SaveButton.Content = "Salvar alterações";
        Feedback.Text = "";
    }

    private void Switch_Click(object sender, RoutedEventArgs e) => _accounts.Prompt();

    private void SignOut_Click(object sender, RoutedEventArgs e)
    {
        if (Application.Current?.MainWindow is not MainWindow main) return;
        foreach (var wall in Application.Current.Windows.OfType<WallModeWindow>().ToList()) wall.Close();
        _accounts.SignOut();
        main.Hide();
        if (_accounts.Prompt()) main.RestoreFromTray();
    }

    private void Save_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            _accounts.SaveAccount(Username.Text, NewPassword.Password, Role.SelectedIndex == 1,
                editing: Names.SelectedItem != null);
            Feedback.Text = "Conta salva.";
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException)
        {
            Feedback.Text = ex.Message;
        }
        finally { NewPassword.Clear(); }
    }
}