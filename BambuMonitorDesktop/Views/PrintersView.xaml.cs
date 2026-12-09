using System.Windows;
using System.Windows.Controls;
using BambuMonitor.ViewModels;
using UserControl = System.Windows.Controls.UserControl;

namespace BambuMonitor.Views;

public partial class PrintersView : UserControl
{
    public PrintersView()
    {
        InitializeComponent();
    }

    private void AccessCodeBox_PasswordChanged(object sender, RoutedEventArgs e)
    {
        if (DataContext is PrintersViewModel vm && sender is PasswordBox pb)
        {
            vm.NewAccessCode = pb.Password;
        }
    }
}
