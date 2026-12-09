using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using BambuMonitor.Models;
using BambuMonitor.Services;

namespace BambuMonitor.ViewModels;

public sealed class GlobalSearchHit
{
    public string Category { get; set; } = string.Empty;
    public string Title { get; set; } = string.Empty;
    public string Subtitle { get; set; } = string.Empty;
    public string TargetSection { get; set; } = "Dashboard";
    public string? PrinterId { get; set; }
}

public partial class MainViewModel : ObservableObject
{
    private readonly AppWorkspaceStore _store;

    [ObservableProperty] private string currentSection = "Dashboard";
    [ObservableProperty] private string appTitle = "EXPOMIX BAMBU";
    [ObservableProperty] private string clockDisplay = DateTime.Now.ToString("dd/MM/yyyy HH:mm:ss");
    [ObservableProperty] private string syncStatusDisplay = "Sincronizado";
    [ObservableProperty] private string footerStatus = "Banco SQLite local ativo";
    [ObservableProperty] private bool hasNoSearchHits;
    [ObservableProperty] private bool toastHasTarget;
    public AlertItem? ToastAlert { get; private set; }
    [ObservableProperty] private string autoSaveDisplay = "Salvamento automático ativo";
    [ObservableProperty] private int unacknowledgedAlertsCount;
    [ObservableProperty] private bool hasPendingAlerts;
    [ObservableProperty] private bool isDemoModeActive;
    [ObservableProperty] private string globalSearchQuery = string.Empty;
    [ObservableProperty] private bool isSearchPopupOpen;
    [ObservableProperty] private string toastMessage = string.Empty;
    [ObservableProperty] private bool isToastVisible;
    [ObservableProperty] private bool isToastError;

    [ObservableProperty] private object? currentViewModel;

    public DashboardViewModel DashboardVm { get; }
    public PrintersViewModel PrintersVm { get; }
    public PrinterDetailViewModel PrinterDetailVm { get; }
    public FilamentsViewModel FilamentsVm { get; }
    public HistoryViewModel HistoryVm { get; }
    public CostsViewModel CostsVm { get; }
    public ProjectsViewModel ProjectsVm { get; }
    public MaintenanceViewModel MaintenanceVm { get; }
    public AlertsViewModel AlertsVm { get; }
    public SettingsViewModel SettingsVm { get; }

    public ObservableCollection<GlobalSearchHit> SearchHits { get; } = [];

    public event Action? WallModeRequested;

    public MainViewModel(
        AppWorkspaceStore store,
        DashboardViewModel dashboardVm,
        PrintersViewModel printersVm,
        PrinterDetailViewModel printerDetailVm,
        FilamentsViewModel filamentsVm,
        HistoryViewModel historyVm,
        CostsViewModel costsVm,
        ProjectsViewModel projectsVm,
        MaintenanceViewModel maintenanceVm,
        AlertsViewModel alertsVm,
        SettingsViewModel settingsVm)
    {
        _store = store;
        DashboardVm = dashboardVm;
        PrintersVm = printersVm;
        PrinterDetailVm = printerDetailVm;
        FilamentsVm = filamentsVm;
        HistoryVm = historyVm;
        CostsVm = costsVm;
        ProjectsVm = projectsVm;
        MaintenanceVm = maintenanceVm;
        AlertsVm = alertsVm;
        SettingsVm = settingsVm;

        _store.StateTicked += RefreshHeaderStatus;
        _store.CollectionsReloaded += RefreshHeaderStatus;
        _store.ToastRequested += (m, e) => { ToastAlert = null; ToastHasTarget = false; ShowToast(m, e); };
        _store.AlertToast += a =>
        {
            ShowToast($"{a.PrinterName}: {a.Description}", a.Severity == AlertSeverity.Critical);
            ToastAlert = a;
            ToastHasTarget = true;
        };
        _store.AutoSaved += () => AutoSaveDisplay = $"Salvo automaticamente às {DateTime.Now:HH:mm:ss}";

        DashboardVm.PrinterSelected += OpenPrinterDetail;
        PrintersVm.PrinterSelected += OpenPrinterDetail;
        PrintersVm.NavigateToConnectionsRequested += () =>
        {
            SettingsVm.SelectedTabIndex = 2;
            Navigate("Settings");
        };

        CurrentViewModel = DashboardVm;
    }

    public void OnInitialized()
    {
        AppTitle = _store.Settings.AppTitle;
        RefreshHeaderStatus();
        DashboardVm.RefreshAll(forceCharts: true);
    }

    partial void OnGlobalSearchQueryChanged(string value)
    {
        SearchHits.Clear();
        HasNoSearchHits = false;
        if (string.IsNullOrWhiteSpace(value))
        {
            IsSearchPopupOpen = false;
            return;
        }

        var q = value.Trim();
        foreach (var p in _store.Printers.Where(x =>
            x.Name.Contains(q, StringComparison.OrdinalIgnoreCase) ||
            x.IpAddress.Contains(q, StringComparison.OrdinalIgnoreCase) ||
            x.SerialNumber.Contains(q, StringComparison.OrdinalIgnoreCase) ||
            x.CurrentJobName.Contains(q, StringComparison.OrdinalIgnoreCase)))
        {
            SearchHits.Add(new GlobalSearchHit
            {
                Category = p.IsDemo ? "Impressora (DEMO)" : "Impressora",
                Title = p.Name,
                Subtitle = $"{p.StatusLabel} · {p.IpAddress}",
                TargetSection = "PrinterDetail",
                PrinterId = p.Id
            });
        }

        foreach (var f in _store.Filaments.Where(x =>
            x.Material.Contains(q, StringComparison.OrdinalIgnoreCase) ||
            x.ColorName.Contains(q, StringComparison.OrdinalIgnoreCase) ||
            x.Brand.Contains(q, StringComparison.OrdinalIgnoreCase)))
        {
            SearchHits.Add(new GlobalSearchHit
            {
                Category = "Filamento",
                Title = $"{f.Material} · {f.ColorName}",
                Subtitle = $"{f.RemainingGrams:0}g · {f.Brand}",
                TargetSection = "Filaments"
            });
        }

        foreach (var j in _store.Jobs.Where(x =>
            x.JobName.Contains(q, StringComparison.OrdinalIgnoreCase) ||
            x.PrinterName.Contains(q, StringComparison.OrdinalIgnoreCase)).Take(5))
        {
            SearchHits.Add(new GlobalSearchHit
            {
                Category = "Histórico",
                Title = j.JobName,
                Subtitle = $"{j.PrinterName} · {j.StartedAt:dd/MM HH:mm}",
                TargetSection = "History"
            });
        }

        foreach (var m in _store.MaintenanceTasks.Where(x =>
            x.Title.Contains(q, StringComparison.OrdinalIgnoreCase) ||
            x.PrinterName.Contains(q, StringComparison.OrdinalIgnoreCase)).Take(4))
        {
            SearchHits.Add(new GlobalSearchHit
            {
                Category = "Manutenção",
                Title = m.Title,
                Subtitle = $"{m.PrinterName} · {m.DueLabel}",
                TargetSection = "Maintenance"
            });
        }

        HasNoSearchHits = SearchHits.Count == 0;
        IsSearchPopupOpen = true; // mostra também o estado "nenhum resultado"
    }

    public void ReopenSearch() { if (!string.IsNullOrWhiteSpace(GlobalSearchQuery)) IsSearchPopupOpen = true; }
    public void CloseSearch() => IsSearchPopupOpen = false;

    [RelayCommand]
    public void SelectSearchHit(GlobalSearchHit? hit)
    {
        if (hit == null) return;
        IsSearchPopupOpen = false;
        GlobalSearchQuery = string.Empty;

        if (hit.TargetSection == "PrinterDetail" && !string.IsNullOrWhiteSpace(hit.PrinterId))
        {
            var printer = _store.Printers.FirstOrDefault(x => x.Id == hit.PrinterId);
            if (printer != null) OpenPrinterDetail(printer);
            return;
        }
        Navigate(hit.TargetSection);
    }

    [RelayCommand]
    public void Navigate(string section)
    {
        CurrentSection = section;
        IsSearchPopupOpen = false;

        CurrentViewModel = section switch
        {
            "Dashboard" => Activate(DashboardVm, () => DashboardVm.RefreshAll(forceCharts: false)),
            "Printers" => Activate(PrintersVm, () => PrintersVm.Refresh()),
            "Filaments" => Activate(FilamentsVm, () => FilamentsVm.Refresh()),
            "History" => Activate(HistoryVm, () => { HistoryVm.IsDayView = false; HistoryVm.Refresh(); }),
            "Costs" => Activate(CostsVm, () => CostsVm.Refresh()),
            "Projects" => Activate(ProjectsVm, () => ProjectsVm.Refresh()),
            "Maintenance" => Activate(MaintenanceVm, () => MaintenanceVm.Refresh()),
            "Alerts" => Activate(AlertsVm, () => AlertsVm.Refresh()),
            "Settings" => Activate(SettingsVm, () => SettingsVm.Refresh()),
            _ => DashboardVm
        };
    }

    public void OpenPrinterDetail(PrinterModel printer)
    {
        CurrentSection = "Printers";
        PrinterDetailVm.LoadPrinter(printer);
        CurrentViewModel = PrinterDetailVm;
    }

    /// <summary>Abre a tela relacionada a um alerta/notificação (histórico do dia, impressora, estoque, manutenção...).</summary>
    public void OpenAlert(AlertItem alert)
    {
        IsToastVisible = false;
        ToastHasTarget = false;
        switch (alert.Category)
        {
            case AlertCategory.JobCompleted:
            case AlertCategory.PrintFailed:
            case AlertCategory.PrintPaused:
                Navigate("History");
                HistoryVm.OpenDay(alert.Timestamp.Date, alert.PrinterId);
                break;
            case AlertCategory.Disconnected:
            case AlertCategory.CommFailed:
            case AlertCategory.AbnormalTemperature:
                var printer = _store.Printers.FirstOrDefault(p => p.Id == alert.PrinterId);
                if (printer != null) OpenPrinterDetail(printer); else Navigate("Printers");
                break;
            case AlertCategory.LowStock:
                Navigate("Filaments");
                break;
            case AlertCategory.MaintenanceDue:
                Navigate("Maintenance");
                break;
            default:
                Navigate("Alerts");
                break;
        }
    }

    [RelayCommand]
    private void OpenWallMode() => WallModeRequested?.Invoke();

    [RelayCommand]
    private void SaveNow() => _store.SaveAll();

    [RelayCommand]
    private void DismissToast() => IsToastVisible = false;

    private static T Activate<T>(T vm, Action onEnter)
    {
        onEnter();
        return vm;
    }

    private void RefreshHeaderStatus()
    {
        AppTitle = _store.Settings.AppTitle;
        ClockDisplay = DateTime.Now.ToString("dd/MM/yyyy · HH:mm:ss");
        SyncStatusDisplay = $"Atualizado às {_store.LastSyncLocal:HH:mm:ss}";
        UnacknowledgedAlertsCount = _store.Alerts.Count(a => !a.IsAcknowledged);
        HasPendingAlerts = UnacknowledgedAlertsCount > 0;
        IsDemoModeActive = _store.Settings.DemoModeEnabled || _store.Printers.Any(p => p.IsDemo);
        FooterStatus = IsDemoModeActive
            ? "Modo demonstração ativo (dados simulados claramente identificados como DEMO) · Persistência SQLite local"
            : "Monitoramento operacional · Persistência SQLite local";
    }

    private async void ShowToast(string message, bool isError)
    {
        ToastMessage = message;
        IsToastError = isError;
        IsToastVisible = true;
        await Task.Delay(3800);
        if (ToastMessage == message)
            IsToastVisible = false;
    }
}
