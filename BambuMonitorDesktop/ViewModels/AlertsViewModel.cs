using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using BambuMonitor.Data.Repositories;
using BambuMonitor.Models;
using BambuMonitor.Services;

namespace BambuMonitor.ViewModels;

public partial class AlertsViewModel : ObservableObject
{
    private readonly AppWorkspaceStore _store;
    private readonly AlertRepository _repo;

    [ObservableProperty] private string selectedSeverity = "Todos";
    [ObservableProperty] private bool onlyUnacknowledged;
    [ObservableProperty] private int pendingCount;
    [ObservableProperty] private int criticalCount;

    public ObservableCollection<AlertItem> FilteredAlerts { get; } = [];
    public string[] SeverityOptions { get; } = ["Todos", "Crítico", "Atenção", "Informativo"];

    public AlertsViewModel(AppWorkspaceStore store, AlertRepository repo)
    {
        _store = store;
        _repo = repo;
        _store.CollectionsReloaded += Refresh;
        _store.StateTicked += RefreshCounts;
    }

    partial void OnSelectedSeverityChanged(string value) => ApplyFilter();
    partial void OnOnlyUnacknowledgedChanged(bool value) => ApplyFilter();

    public void Refresh()
    {
        RefreshCounts();
        ApplyFilter();
    }

    private void RefreshCounts()
    {
        PendingCount = _store.Alerts.Count(a => !a.IsAcknowledged);
        CriticalCount = _store.Alerts.Count(a => !a.IsAcknowledged && a.Severity == AlertSeverity.Critical);
    }

    private void ApplyFilter()
    {
        FilteredAlerts.Clear();
        var items = _store.Alerts.Where(a =>
        {
            if (OnlyUnacknowledged && a.IsAcknowledged) return false;
            if (SelectedSeverity != "Todos" && a.SeverityLabel != SelectedSeverity) return false;
            return true;
        });
        foreach (var a in items) FilteredAlerts.Add(a);
    }

    [RelayCommand]
    private void Acknowledge(AlertItem? alert)
    {
        if (alert == null) return;
        alert.IsAcknowledged = true;
        _repo.SetAcknowledged(alert.Id, true);
        Refresh();
    }

    [RelayCommand]
    private void AcknowledgeAll()
    {
        foreach (var a in _store.Alerts) a.IsAcknowledged = true;
        _repo.AcknowledgeAll();
        Refresh();
        _store.NotifyToast("Todos os alertas foram reconhecidos.");
    }
}
