using System.Windows;
using BambuMonitor.Models;
using Button = System.Windows.Controls.Button;
using UserControl = System.Windows.Controls.UserControl;

namespace BambuMonitor.Views;

public partial class AlertsView : UserControl
{
    public AlertsView()
    {
        InitializeComponent();
    }

    private void OpenAlert_Click(object sender, RoutedEventArgs e)
    {
        if (sender is Button { Tag: AlertItem alert } && System.Windows.Application.Current.MainWindow is MainWindow main)
            main.OpenAlert(alert);
    }
}
