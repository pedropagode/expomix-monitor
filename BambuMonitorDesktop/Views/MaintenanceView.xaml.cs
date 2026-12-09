using System.Windows;
using System.Windows.Controls.Primitives;
using BambuMonitor.Controls;
using BambuMonitor.Models;
using BambuMonitor.ViewModels;
using Button = System.Windows.Controls.Button;
using UserControl = System.Windows.Controls.UserControl;

namespace BambuMonitor.Views;

public partial class MaintenanceView : UserControl
{
    public MaintenanceView()
    {
        InitializeComponent();
    }

    private MaintenanceViewModel? Vm => DataContext as MaintenanceViewModel;

    // ------------------------------------------------------------ Agendamento

    private static Popup? FindPopup(DependencyObject? d)
    {
        while (d != null)
        {
            if (d is Popup p) return p;
            d = LogicalTreeHelper.GetParent(d) ?? System.Windows.Media.VisualTreeHelper.GetParent(d);
        }
        return null;
    }

    private static MiniCalendar? FindCalendar(DependencyObject? d)
    {
        if (d is MiniCalendar c) return c;
        if (d == null) return null;
        foreach (var child in LogicalTreeHelper.GetChildren(d))
            if (child is DependencyObject dep && FindCalendar(dep) is { } found) return found;
        return null;
    }

    private void SchedOpen_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { Tag: Popup popup, DataContext: ComponentHealthItem item }) return;
        popup.IsOpen = true;
        // mostra a data já agendada (ou o mês atual) no calendário
        if (FindCalendar(popup.Child) is { } cal) cal.SelectedDate = item.ScheduledFor;
    }

    private void SchedChip_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { DataContext: ComponentHealthItem item } b || Vm == null) return;
        int days = int.TryParse(b.Tag?.ToString(), out var n) ? n : 0;
        if (days < 0) days = item.IntervalDays > 0 ? item.IntervalDays : 7;
        Vm.ScheduleOnDate(item, DateTime.Today.AddDays(days));
        if (FindPopup(b) is { } p) p.IsOpen = false;
    }

    private void SchedCal_Selected(object? sender, DateTime date)
    {
        if (sender is not MiniCalendar cal || cal.DataContext is not ComponentHealthItem item || Vm == null) return;
        Vm.ScheduleOnDate(item, date);
        if (FindPopup(cal) is { } p) p.IsOpen = false;
    }

    // ------------------------------------------------------------ Importação de arquivos

    private async void ImportFiles_Click(object sender, RoutedEventArgs e)
    {
        var dlg = new Microsoft.Win32.OpenFileDialog
        {
            Title = "Arquivos de impressão da Bambu",
            Filter = "Arquivos de impressão (*.3mf;*.gcode)|*.3mf;*.gcode|Todos os arquivos (*.*)|*.*",
            Multiselect = true
        };
        if (dlg.ShowDialog() == true && Vm != null)
            await Vm.ImportFilesAsync(dlg.FileNames);
    }

    private async void Analysis_Drop(object sender, System.Windows.DragEventArgs e)
    {
        if (e.Data.GetData(System.Windows.DataFormats.FileDrop) is string[] files && Vm != null)
        {
            var ok = files.Where(f => f.EndsWith(".3mf", StringComparison.OrdinalIgnoreCase) || f.EndsWith(".gcode", StringComparison.OrdinalIgnoreCase));
            await Vm.ImportFilesAsync(ok);
        }
    }
}
