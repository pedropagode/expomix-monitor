using System.Windows;
using System.Windows.Controls;
using BambuMonitor.ViewModels;
using UserControl = System.Windows.Controls.UserControl;

namespace BambuMonitor.Views;

public partial class PrinterDetailView : UserControl
{
    public PrinterDetailView()
    {
        InitializeComponent();
    }

    private void DetailAccessBox_PasswordChanged(object sender, RoutedEventArgs e)
    {
        if (DataContext is PrinterDetailViewModel vm && sender is PasswordBox pb)
        {
            vm.EditNewAccessCode = pb.Password;
        }
    }
}
