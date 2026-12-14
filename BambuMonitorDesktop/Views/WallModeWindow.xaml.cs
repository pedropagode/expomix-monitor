using System.Windows;
using System.Windows.Input;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using BambuMonitor.ViewModels;
using KeyEventArgs = System.Windows.Input.KeyEventArgs;

namespace BambuMonitor.Views;

public partial class WallModeWindow : Window
{
    private readonly System.Windows.Threading.DispatcherTimer _clock =
        new() { Interval = TimeSpan.FromSeconds(1) };

    public WallModeWindow(WallModeViewModel vm)
    {
        InitializeComponent();
        DataContext = vm;
        _clock.Tick += (_, _) => vm.ClockDisplay = DateTime.Now.ToString("dd/MM/yyyy · HH:mm:ss");
        Loaded += (_, _) => _clock.Start();
        Closed += (_, _) => _clock.Stop();
    }

    private void ToggleFullscreen_Click(object sender, RoutedEventArgs e) => ToggleFullscreen();

    private void ToggleFullscreen()
    {
        if (WindowStyle == WindowStyle.None)
        {
            WindowState = WindowState.Normal;
            WindowStyle = WindowStyle.SingleBorderWindow;
            Width = 1050;
            Height = 720;
        }
        else
        {
            WindowStyle = WindowStyle.None;
            WindowState = WindowState.Maximized;
        }
    }

    private void CloseWall_Click(object sender, RoutedEventArgs e) => Close();

    private void Window_Loaded(object sender, RoutedEventArgs e) => UpdatePrinterWallColumns();

    private void Window_SizeChanged(object sender, SizeChangedEventArgs e) => UpdatePrinterWallColumns();

    private void UpdatePrinterWallColumns()
    {
        if (PrinterWallItems == null) return;

        PrinterWallItems.ApplyTemplate();
        var grid = FindVisualChild<UniformGrid>(PrinterWallItems);
        if (grid == null) return;

        var available = Math.Max(1, ActualWidth - 60);
        var columns = Math.Clamp((int)(available / 365), 1, 5);
        grid.Columns = Math.Max(1, Math.Min(columns, PrinterWallItems.Items.Count));
    }

    private static T? FindVisualChild<T>(DependencyObject parent) where T : DependencyObject
    {
        for (var i = 0; i < VisualTreeHelper.GetChildrenCount(parent); i++)
        {
            var child = VisualTreeHelper.GetChild(parent, i);
            if (child is T match) return match;

            var descendant = FindVisualChild<T>(child);
            if (descendant != null) return descendant;
        }

        return null;
    }

    private void Window_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Escape) Close();
        if (e.Key == Key.F11) { ToggleFullscreen(); e.Handled = true; }
    }
}
