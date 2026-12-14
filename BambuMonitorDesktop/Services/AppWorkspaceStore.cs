using System.Collections.ObjectModel;
using System.IO;
using System.Text.Json;
using System.Windows;
using System.Windows.Threading;
using BambuMonitor.Data;
using BambuMonitor.Data.Repositories;
using BambuMonitor.Models;
using Application = System.Windows.Application;

namespace BambuMonitor.Services;

public sealed class AppWorkspaceStore : IDisposable
{
    private readonly AppDbContext _db;
    private readonly SettingsRepository _settingsRepo;
    private readonly PrinterRepository _printerRepo;
    private readonly FilamentRepository _filamentRepo;
    private readonly JobHistoryRepository _jobRepo;
    private readonly AlertRepository _alertRepo;
    private readonly MaintenanceRepository _maintRepo;
    private readonly ThemeService _themeService;
    private readonly BambuLanMqttService _mqttService;
    private readonly AlertService _alertService;
    private readonly CostCalculationService _costService;
    private readonly SecretProtectionService _secrets;
    private readonly WindowsIntegrationService _windows;
    private readonly LoggingService _logger;
    private readonly DispatcherTimer _timer = new();
    private readonly DispatcherTimer _autoSaveTimer = new() { Interval = TimeSpan.FromSeconds(30) };

    public AppSettings Settings { get; private set; } = new();
    public ObservableCollection<PrinterModel> Printers { get; } = [];
    public ObservableCollection<FilamentRollModel> Filaments { get; } = [];
    public ObservableCollection<PrintJobRecord> Jobs { get; } = [];
    public ObservableCollection<AlertItem> Alerts { get; } = [];
    public ObservableCollection<MaintenanceTask> MaintenanceTasks { get; } = [];
    public ObservableCollection<PrinterEventRecord> Events { get; } = [];

    public event Action? StateTicked;
    public event Action? CollectionsReloaded;
    public event Action? FilamentStockChanged;
    internal void NotifyFilamentStockChanged() => FilamentStockChanged?.Invoke();
    public event Action<string, bool>? ToastRequested; // (message, isError)
    public event Action? AutoSaved;
    /// <summary>Alerta novo para exibir como aviso clicável dentro do app.</summary>
    public event Action<AlertItem>? AlertToast;

    public DateTime? LastAutoSaveLocal { get; private set; }

    public DateTime LastSyncLocal { get; private set; } = DateTime.Now;
    public bool IsSyncing { get; private set; }

    public AppWorkspaceStore(
        AppDbContext db,
        SettingsRepository settingsRepo,
        PrinterRepository printerRepo,
        FilamentRepository filamentRepo,
        JobHistoryRepository jobRepo,
        AlertRepository alertRepo,
        MaintenanceRepository maintRepo,
        ThemeService themeService,
        BambuLanMqttService mqttService,
        AlertService alertService,
        CostCalculationService costService,
        SecretProtectionService secrets,
        WindowsIntegrationService windows,
        LoggingService logger)
    {
        _db = db;
        _settingsRepo = settingsRepo;
        _printerRepo = printerRepo;
        _filamentRepo = filamentRepo;
        _jobRepo = jobRepo;
        _alertRepo = alertRepo;
        _maintRepo = maintRepo;
        _themeService = themeService;
        _mqttService = mqttService;
        _alertService = alertService;
        _costService = costService;
        _secrets = secrets;
        _windows = windows;
        _logger = logger;

        _mqttService.TelemetryUpdated += OnRealPrinterTelemetry;
        _mqttService.PrinterEventDetected += OnRealPrinterEvent;
        _alertService.AlertRaised += OnAlertRaised;
    }

    public async Task InitializeAsync()
    {
        _db.InitializeAndMigrate();
        Settings = _settingsRepo.Load();
        if (string.IsNullOrWhiteSpace(Settings.AppTitle) ||
            Settings.AppTitle.Equals("Bambu Monitor", StringComparison.OrdinalIgnoreCase))
            Settings.AppTitle = "EXPOMIX BAMBU"; // nome anterior do aplicativo
        ImportLegacyJsonIfNeeded();

        // v2.6.6: modo DEMO desativado por padrão e sem criação automática de dados fictícios.
        // Mantém registros DEMO antigos isolados, mas não inicia a simulação.
        if (Settings.DemoModeEnabled)
        {
            Settings.DemoModeEnabled = false;
            _settingsRepo.Save(Settings);
        }

        ReloadAllCollections();
        _themeService.ApplyPalette(Settings.Palette);

        ConfigureTimer();
        _timer.Start();

        _autoSaveTimer.Tick -= OnAutoSaveTick;
        _autoSaveTimer.Tick += OnAutoSaveTick;
        _autoSaveTimer.Start();

        // Conexões LAN reais são iniciadas em segundo plano para não atrasar a abertura da janela
        // (uma impressora desligada poderia segurar o carregamento por vários segundos).
        _ = StartRealMonitoringAsync();
        await Task.CompletedTask;
        _logger.Info("App", $"Workspace inicializado ({Printers.Count} impressoras, {Filaments.Count} filamentos).");
    }

    private async Task StartRealMonitoringAsync()
    {
        foreach (var p in Printers.Where(x => !x.IsDemo && x.IsMonitoringEnabled).ToList())
        {
            try
            {
                await _mqttService.StartMonitoringAsync(p);
            }
            catch (Exception ex)
            {
                _logger.Warn("LAN", $"Falha ao iniciar monitoramento de {p.Name}: {ex.Message}");
            }
        }
    }

    private void OnAutoSaveTick(object? sender, EventArgs e)
    {
        try
        {
            SaveAll(quiet: true);
            LastAutoSaveLocal = DateTime.Now;
            AutoSaved?.Invoke();
        }
        catch (Exception ex)
        {
            _logger.Error("AutoSave", "Falha no salvamento automático", ex);
        }
    }

    public void ConfigureTimer()
    {
        _timer.Stop();
        _timer.Interval = TimeSpan.FromSeconds(Math.Clamp(Settings.RefreshIntervalSeconds, 1, 60));
        _timer.Tick -= OnTimerTick;
        _timer.Tick += OnTimerTick;
        _timer.Start();
    }

    private void OnTimerTick(object? sender, EventArgs e)
    {
        IsSyncing = true;
        try
        {
            EvaluateRealPrinterHealth();
            EvaluateInventoryAndMaintenanceAlerts();
            LastSyncLocal = DateTime.Now;
            StateTicked?.Invoke();
        }
        catch (Exception ex)
        {
            _logger.Error("Loop", "Erro no ciclo de atualização", ex);
        }
        finally
        {
            IsSyncing = false;
        }
    }

    private void OnRealPrinterTelemetry(PrinterModel printer)
    {
        var dispatcher = Application.Current?.Dispatcher;
        if (dispatcher != null && !dispatcher.CheckAccess())
        {
            _ = dispatcher.InvokeAsync(() => OnRealPrinterTelemetry(printer));
            return;
        }
        if (printer.NozzleTemp.HasValue && printer.NozzleTemp > printer.MaxNozzleTempAlert)
        {
            _alertService.TryRaiseAlert(
                printer.Id, printer.Name, AlertCategory.AbnormalTemperature, AlertSeverity.Critical,
                $"Temperatura do bico acima do limite configurado ({printer.NozzleTemp:0.#}°C > {printer.MaxNozzleTempAlert:0}°C).",
                Settings.Notifications, false, $"temp-noz-{printer.Id}");
        }
        if (printer.BedTemp.HasValue && printer.BedTemp > printer.MaxBedTempAlert)
        {
            _alertService.TryRaiseAlert(
                printer.Id, printer.Name, AlertCategory.AbnormalTemperature, AlertSeverity.Critical,
                $"Temperatura da mesa acima do limite configurado ({printer.BedTemp:0.#}°C > {printer.MaxBedTempAlert:0}°C).",
                Settings.Notifications, false, $"temp-bed-{printer.Id}");
        }
        // Falhas de impressão são notificadas pelo JobRecorder somente quando ele confirma
        // uma transição real de trabalho ativo para FAILED. Não notificar snapshots antigos.
        StateTicked?.Invoke();
    }

    private void OnRealPrinterEvent(PrinterModel printer, string eventType, string desc)
    {
        var ev = new PrinterEventRecord
        {
            PrinterId = printer.Id,
            PrinterName = printer.Name,
            Timestamp = DateTime.Now,
            EventType = eventType,
            Description = desc,
            IsDemo = false
        };
        _jobRepo.AddEvent(ev);
        Application.Current?.Dispatcher.BeginInvoke(() =>
        {
            Events.Insert(0, ev);
            if (Events.Count > 250) Events.RemoveAt(Events.Count - 1);
        });
    }

    public void RaiseAlert(PrinterModel p, AlertCategory category, AlertSeverity severity, string description, string? dedupeKey = null)
        => _alertService.TryRaiseAlert(p.Id, p.Name, category, severity, description, Settings.Notifications, p.IsDemo, dedupeKey);

    private void OnAlertRaised(AlertItem alert)
    {
        Application.Current?.Dispatcher.BeginInvoke(() =>
        {
            Alerts.Insert(0, alert);
            AlertToast?.Invoke(alert);
            if (Settings.Notifications.EnableWindowsNotifications)
            {
                _windows.ShowBalloonNotification($"EXPOMIX BAMBU · {alert.PrinterName}", alert.Description, alert.Severity, alert);
            }
        });
    }

    private void EvaluateRealPrinterHealth()
    {
        foreach (var p in Printers.Where(x => !x.IsDemo && x.IsMonitoringEnabled))
        {
            if (p.LastCommunicationUtc.HasValue)
            {
                var elapsed = DateTime.UtcNow - p.LastCommunicationUtc.Value;
                if (elapsed.TotalSeconds > p.DisconnectAlertSeconds && p.LanState == LanConnectionState.Connected)
                {
                    p.Status = PrinterStatus.Disconnected;
                    p.StatusLabel = "Desconectada";
                    p.LanState = LanConnectionState.CommFailed;
                    p.LanStateLabel = "Sem resposta";
                    p.RefreshFormattedFields();

                    _alertService.TryRaiseAlert(p.Id, p.Name, AlertCategory.Disconnected, AlertSeverity.Warning,
                        $"Sem comunicação LAN há {elapsed.TotalSeconds:0}s.",
                        Settings.Notifications, false, $"disc-{p.Id}");
                }
            }
        }
    }

    private void EvaluateInventoryAndMaintenanceAlerts()
    {
        foreach (var f in Filaments)
        {
            if (f.AlertLevel == StockAlertLevel.OutOfStock || f.AlertLevel == StockAlertLevel.LowStock || f.AlertLevel == StockAlertLevel.AlmostEmpty)
            {
                _alertService.TryRaiseAlert(
                    f.Id, "Estoque de Filamentos", AlertCategory.LowStock,
                    f.AlertLevel == StockAlertLevel.OutOfStock ? AlertSeverity.Critical : AlertSeverity.Warning,
                    $"{f.Material} {f.ColorName}: {f.AlertBadge} ({f.RemainingGrams:0}g restantes)",
                    Settings.Notifications, f.IsDemo, $"stock-{f.Id}-{f.AlertLevel}");
            }
        }

        foreach (var m in MaintenanceTasks)
        {
            if (m.DueStatus == MaintenanceDueStatus.Overdue)
            {
                _alertService.TryRaiseAlert(
                    m.PrinterId, m.PrinterName, AlertCategory.MaintenanceDue, AlertSeverity.Warning,
                    $"Manutenção vencida: {m.Title}",
                    Settings.Notifications, m.IsDemo, $"maint-{m.Id}");
            }
        }
    }

    public void ReloadAllCollections(bool preservePrinters = false)
    {
        if (!preservePrinters)
        {
            Printers.Clear();
            foreach (var p in _printerRepo.GetAll().Where(p => !p.IsDemo)) Printers.Add(p);
        }

        Filaments.Clear();
        foreach (var f in _filamentRepo.GetAll().Where(item => !item.IsDemo)) Filaments.Add(f);

        Jobs.Clear();
        foreach (var j in _jobRepo.GetAll().Where(item => !item.IsDemo)) Jobs.Add(j);

        Alerts.Clear();
        foreach (var a in _alertRepo.GetAll().Where(item => !item.IsDemo)) Alerts.Add(a);

        MaintenanceTasks.Clear();
        foreach (var m in _maintRepo.GetAll().Where(item => !item.IsDemo && item.Category != "Lubrificação")) MaintenanceTasks.Add(m);
        SyncMaintenanceHours();

        Events.Clear();
        foreach (var ev in _jobRepo.GetEvents().Where(item => !item.IsDemo)) Events.Add(ev);

        CollectionsReloaded?.Invoke();
    }

    public void SyncMaintenanceHours()
    {
        var map = Printers.ToDictionary(p => p.Id, p => p.TotalPrintHours);
        foreach (var m in MaintenanceTasks)
        {
            if (map.TryGetValue(m.PrinterId, out var hrs))
            {
                m.CurrentPrinterHours = hrs;
                m.NotifyDerived();
            }
        }
    }

    public void SaveSettings(bool quiet = false)
    {
        using var change = ChangeJournal.Begin("Alterar configurações");
        _settingsRepo.Save(Settings);
        ConfigureTimer();
        if (!quiet) NotifyToast("Configurações salvas localmente.");
    }

    /// <summary>Salva configurações sem recriar o timer nem exibir aviso (usado pelo salvamento automático).</summary>
    public void SaveSettingsQuiet() => _settingsRepo.Save(Settings);

    public void ReloadSettingsFromDatabase()
    {
        Settings = _settingsRepo.Load();
        _themeService.ApplyPalette(Settings.Palette);
        ConfigureTimer();
    }

    public void SaveAll(bool quiet = false)
    {
        _settingsRepo.Save(Settings);
        foreach (var p in Printers) _printerRepo.Upsert(p);
        foreach (var f in Filaments) _filamentRepo.Upsert(f);
        foreach (var m in MaintenanceTasks) _maintRepo.Upsert(m);
        if (!quiet) NotifyToast($"Dados salvos no SQLite ({DateTime.Now:HH:mm:ss}).");
    }

    public async Task SavePrinterAsync(PrinterModel printer, string? newPlainAccessCode = null)
    {
        if (!string.IsNullOrWhiteSpace(newPlainAccessCode))
        {
            printer.EncryptedAccessCode = _secrets.Protect(newPlainAccessCode);
        }

        using (ChangeJournal.Begin($"Salvar impressora {printer.Name}"))
            _printerRepo.Upsert(printer);
        if (!Printers.Any(x => x.Id == printer.Id))
        {
            Printers.Add(printer);
        }

        if (!printer.IsDemo && printer.IsMonitoringEnabled)
        {
            await _mqttService.StartMonitoringAsync(printer);
        }
        else if (!printer.IsMonitoringEnabled)
        {
            await _mqttService.StopMonitoringAsync(printer.Id);
        }

        CollectionsReloaded?.Invoke();
        NotifyToast($"Impressora '{printer.Name}' salva.");
    }

    public async Task DeletePrinterAsync(PrinterModel printer)
    {
        await _mqttService.StopMonitoringAsync(printer.Id);
        using (ChangeJournal.Begin($"Remover impressora {printer.Name}"))
            _printerRepo.Delete(printer.Id);
        Printers.Remove(printer);
        CollectionsReloaded?.Invoke();
        NotifyToast($"Impressora '{printer.Name}' removida.");
    }

    public async Task ReloadPrinterAsync(string id)
    {
        await _mqttService.StopMonitoringAsync(id);
        var previous = Printers.FirstOrDefault(p => p.Id == id);
        if (previous != null) Printers.Remove(previous);
        var restored = _printerRepo.GetAll().FirstOrDefault(p => p.Id == id && !p.IsDemo);
        if (restored == null) return;
        Printers.Add(restored);
        if (restored.IsMonitoringEnabled) await _mqttService.StartMonitoringAsync(restored);
    }

    public void SaveFilament(FilamentRollModel roll)
    {
        using var change = ChangeJournal.Begin("Salvar filamento");
        _filamentRepo.Upsert(roll);
        if (!Filaments.Any(x => x.Id == roll.Id))
            Filaments.Add(roll);
        roll.NotifyDerived();
        CollectionsReloaded?.Invoke();
        NotifyToast($"Filamento {roll.Material} ({roll.ColorName}) salvo.");
    }

    public void DeleteFilament(FilamentRollModel roll)
    {
        using var change = ChangeJournal.Begin("Excluir filamento");
        _filamentRepo.Delete(roll.Id);
        Filaments.Remove(roll);
        CollectionsReloaded?.Invoke();
        NotifyToast($"Filamento '{roll.ColorName}' removido.");
    }

    public void SaveMaintenanceTask(MaintenanceTask task)
    {
        using var change = ChangeJournal.Begin("Salvar tarefa de manutenção");
        _maintRepo.Upsert(task);
        if (!MaintenanceTasks.Any(x => x.Id == task.Id))
            MaintenanceTasks.Add(task);
        SyncMaintenanceHours();
        CollectionsReloaded?.Invoke();
        NotifyToast($"Tarefa '{task.Title}' salva.");
    }

    public void MarkMaintenanceDone(MaintenanceTask task)
    {
        using var change = ChangeJournal.Begin("Concluir tarefa de manutenção");
        task.LastExecutedAt = DateTime.Now;
        var p = Printers.FirstOrDefault(x => x.Id == task.PrinterId);
        task.LastExecutedPrintHours = p?.TotalPrintHours ?? task.CurrentPrinterHours;
        _maintRepo.Upsert(task);

        if (p != null)
        {
            var ev = new PrinterEventRecord
            {
                PrinterId = p.Id,
                PrinterName = p.Name,
                Timestamp = DateTime.Now,
                EventType = "Maintenance",
                Description = $"Manutenção realizada: {task.Title}",
                IsDemo = p.IsDemo
            };
            _jobRepo.AddEvent(ev);
            Events.Insert(0, ev);
        }

        task.NotifyDerived();
        NotifyToast($"Manutenção '{task.Title}' registrada!");
    }

    public void DeleteMaintenanceTask(MaintenanceTask task)
    {
        using var change = ChangeJournal.Begin("Excluir tarefa de manutenção");
        _maintRepo.Delete(task.Id);
        MaintenanceTasks.Remove(task);
        NotifyToast("Tarefa removida.");
    }


    public void NotifyToast(string message, bool isError = false)
    {
        ToastRequested?.Invoke(message, isError);
    }

    private void ImportLegacyJsonIfNeeded()
    {
        var legacyPath = Path.Combine(_db.DataDirectory, "settings.json");
        var importedFlag = Path.Combine(_db.DataDirectory, ".legacy-imported");
        if (!File.Exists(legacyPath) || File.Exists(importedFlag)) return;

        try
        {
            using var doc = JsonDocument.Parse(File.ReadAllText(legacyPath));
            var root = doc.RootElement;
            if (root.TryGetProperty("Printers", out var pArr) && pArr.ValueKind == JsonValueKind.Array)
            {
                foreach (var el in pArr.EnumerateArray())
                {
                    var isDemo = el.TryGetProperty("Demo", out var dEl) && dEl.GetBoolean();
                    if (isDemo) continue; // Demo will be seeded cleanly in SQLite

                    var p = new PrinterModel
                    {
                        Name = el.TryGetProperty("Name", out var nEl) ? nEl.GetString() ?? "A1" : "A1",
                        IpAddress = el.TryGetProperty("Ip", out var ipEl) ? ipEl.GetString() ?? "" : "",
                        SerialNumber = el.TryGetProperty("Serial", out var sEl) ? sEl.GetString() ?? "" : "",
                        DefaultFilamentCostPerKg = el.TryGetProperty("FilamentCostKg", out var cEl) ? cEl.GetDouble() : 110.0,
                        DisconnectAlertSeconds = el.TryGetProperty("DisconnectAlertSeconds", out var dsEl) ? dsEl.GetInt32() : 60,
                        PauseAlertMinutes = el.TryGetProperty("PauseAlertMinutes", out var pmEl) ? pmEl.GetInt32() : 30,
                        IsDemo = false
                    };
                    _printerRepo.Upsert(p);
                }
            }
            File.WriteAllText(importedFlag, DateTime.UtcNow.ToString("O"));
            _logger.Info("Migration", "Dados legados de settings.json importados para SQLite.");
        }
        catch (Exception ex)
        {
            _logger.Warn("Migration", $"Falha ao importar settings.json legado: {ex.Message}");
        }
    }

    public void Dispose()
    {
        _timer.Stop();
        _autoSaveTimer.Stop();
        _mqttService.Dispose();
    }
}
