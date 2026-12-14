using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using BambuMonitor.Data.Repositories;
using BambuMonitor.Models;
using BambuMonitor.Services;
using System.Windows;

namespace BambuMonitor.ViewModels;

public partial class AlertsViewModel : ObservableObject
{
    private readonly AppWorkspaceStore _store;
    private readonly AlertRepository _repo;
    private readonly LoggingService _logger;

    [ObservableProperty] private string selectedSeverity = "Todos";
    [ObservableProperty] private bool onlyUnacknowledged;
    [ObservableProperty] private int pendingCount;
    [ObservableProperty] private int criticalCount;

    public ObservableCollection<AlertItem> FilteredAlerts { get; } = [];
    public string[] SeverityOptions { get; } = ["Todos", "Crítico", "Atenção", "Informativo"];

    public AlertsViewModel(AppWorkspaceStore store, AlertRepository repo, LoggingService logger)
    {
        _store = store;
        _repo = repo;
        _logger = logger;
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
        using var change = ChangeJournal.Begin("Reconhecer alerta");
        if (App.Accounts?.AllowAdmin("acknowledge") != true) return;
        App.Accounts.Audit("Ação solicitada · acknowledge");
       
        if (alert == null) return;
        alert.IsAcknowledged = true;
        _repo.SetAcknowledged(alert.Id, true);
        Refresh();
    }

    [RelayCommand]
    private void ClearAcknowledged()
    {
        using var change = ChangeJournal.Begin("Limpar alertas reconhecidos");
        if (App.Accounts?.AllowAdmin("clear acknowledged") != true) return;
        App.Accounts.Audit("Ação solicitada · clear acknowledged");
       
        int count = _store.Alerts.Count(a => a.IsAcknowledged);
        if (count == 0) { _store.NotifyToast("Não há alertas reconhecidos para limpar."); return; }
        var answer = System.Windows.MessageBox.Show($"Remover permanentemente {count} alerta(s) já reconhecido(s)? Os alertas pendentes serão preservados.",
            "Limpar alertas reconhecidos", System.Windows.MessageBoxButton.YesNo, System.Windows.MessageBoxImage.Warning, System.Windows.MessageBoxResult.No);
        if (answer != System.Windows.MessageBoxResult.Yes) return;
        int removed = _repo.DeleteAcknowledged();
        foreach (var alert in _store.Alerts.Where(a => a.IsAcknowledged).ToList()) _store.Alerts.Remove(alert);
        _logger.Info("Alerts", $"Limpeza de alertas reconhecidos: {removed} removido(s); pendentes preservados.");
        Refresh();
        _store.NotifyToast($"{removed} alerta(s) reconhecido(s) removido(s).");
    }

    [RelayCommand]
    private void AcknowledgeAll()
    {
        using var change = ChangeJournal.Begin("Reconhecer alertas");
        if (App.Accounts?.AllowAdmin("acknowledge all") != true) return;
        App.Accounts.Audit("Ação solicitada · acknowledge all");
       
        foreach (var a in _store.Alerts) a.IsAcknowledged = true;
        _repo.AcknowledgeAll();
        Refresh();
        _store.NotifyToast("Todos os alertas foram reconhecidos.");
    }
}
