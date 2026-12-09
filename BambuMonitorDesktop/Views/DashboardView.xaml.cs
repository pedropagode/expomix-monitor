using System.Windows.Controls;
using System.Windows.Input;
using BambuMonitor.Models;
using BambuMonitor.ViewModels;
using UserControl = System.Windows.Controls.UserControl;

namespace BambuMonitor.Views;

public partial class DashboardView : UserControl
{
    public DashboardView()
    {
        InitializeComponent();
    }

    private void PrinterCard_Click(object sender, MouseButtonEventArgs e)
    {
        if (sender is System.Windows.FrameworkElement { Tag: PrinterModel printer } &&
            DataContext is DashboardViewModel vm)
        {
            vm.OpenPrinterCommand.Execute(printer);
        }
    }
}
