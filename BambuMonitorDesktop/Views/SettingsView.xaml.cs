using System.Windows;
using System.Windows.Controls;
using BambuMonitor.ViewModels;
using UserControl = System.Windows.Controls.UserControl;

namespace BambuMonitor.Views;

public partial class SettingsView : UserControl
{
    public SettingsView()
    {
        InitializeComponent();
    }

    private void ConnAccessCodeBox_PasswordChanged(object sender, RoutedEventArgs e)
    {
        if (DataContext is SettingsViewModel vm && sender is PasswordBox pb)
        {
            vm.ConnAccessCode = pb.Password;
        }
    }
}
