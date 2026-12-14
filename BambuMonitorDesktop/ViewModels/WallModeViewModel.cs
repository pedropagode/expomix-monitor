using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using BambuMonitor.Models;
using BambuMonitor.Services;

namespace BambuMonitor.ViewModels;

public partial class WallModeViewModel : ObservableObject
{
    private readonly AppWorkspaceStore _store;

    [ObservableProperty] private string clockDisplay = DateTime.Now.ToString("HH:mm:ss");
    [ObservableProperty] private int onlineCount;
    [ObservableProperty] private int printingCount;
    [ObservableProperty] private int alertsCount;
    [ObservableProperty] private int offlineCount;

    public ObservableCollection<PrinterModel> Printers => _store.Printers;
    public ObservableCollection<AlertItem> ActiveAlerts { get; } = [];
    public ObservableCollection<PrintJobRecord> RecentJobs { get; } = [];

    public WallModeViewModel(AppWorkspaceStore store)
    {
        _store = store;
        _store.StateTicked += Refresh;
        Refresh();
    }

    public void Refresh()
    {
        ClockDisplay = DateTime.Now.ToString("dd/MM/yyyy · HH:mm:ss");
        var nowUtc = DateTime.UtcNow;
        OnlineCount = _store.Printers.Count(p => p.IsDemo
            ? p.Status is PrinterStatus.Printing or PrinterStatus.Idle or PrinterStatus.Paused or PrinterStatus.Preparing
            : p.LanState is LanConnectionState.Connected or LanConnectionState.WaitingData
                || p.LastCommunicationUtc is { } last && (nowUtc - last).TotalSeconds <= 45);
        PrintingCount = _store.Printers.Count(p => p.Status is PrinterStatus.Printing or PrinterStatus.Preparing);
        OfflineCount = Math.Max(0, Printers.Count - OnlineCount);
        var alerts = _store.Alerts.Where(x => !x.IsAcknowledged).ToList();
        AlertsCount = alerts.Count;
        ReplaceIfChanged(ActiveAlerts, alerts.Take(6));
        ReplaceIfChanged(RecentJobs, _store.Jobs.OrderByDescending(j => j.StartedAt).Take(8));
    }

    private static void ReplaceIfChanged<T>(ObservableCollection<T> target, IEnumerable<T> source)
    {
        var items = source.ToList();
        if (target.SequenceEqual(items)) return;
        target.Clear();
        foreach (var item in items) target.Add(item);
    }
}
