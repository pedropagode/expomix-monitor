using System.Windows;

namespace BambuMonitor.Views;

public partial class SplashWindow : Window
{
    public SplashWindow()
    {
        InitializeComponent();
    }

    public void SetStatus(string text)
    {
        StatusLabel.Text = text;
    }
}
