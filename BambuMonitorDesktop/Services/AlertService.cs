using BambuMonitor.Data.Repositories;
using BambuMonitor.Models;

namespace BambuMonitor.Services;

public sealed class AlertService
{
    private readonly AlertRepository _repo;
    private readonly LoggingService _logger;
    private readonly Dictionary<string, DateTime> _dedupeCache = new(StringComparer.OrdinalIgnoreCase);

    public event Action<AlertItem>? AlertRaised;

    public AlertService(AlertRepository repo, LoggingService logger)
    {
        _repo = repo;
        _logger = logger;
    }

    public AlertItem? TryRaiseAlert(
        string printerId,
        string printerName,
        AlertCategory category,
        AlertSeverity severity,
        string description,
        NotificationPreferences prefs,
        bool isDemo,
        string? customDedupeKey = null)
    {
        if (!ShouldNotifyCategory(category, prefs))
            return null;

        var key = customDedupeKey ?? $"{printerId}:{category}:{isDemo}";
        // O cache em memória sozinho é perdido ao fechar o aplicativo. Para falhas de impressão,
        // consulte o SQLite e não reapresente a mesma ocorrência histórica após reiniciar.
        if (category == AlertCategory.PrintFailed && _repo.ExistsByDedupeKey(key)) return null;
        // Uma queda durante suspensão/retomada do Windows deve gerar no máximo um alerta
        // enquanto a ocorrência anterior ainda estiver pendente de reconhecimento.
        if (category == AlertCategory.Disconnected && _repo.ExistsUnacknowledgedByDedupeKey(key)) return null;
        var cooldown = TimeSpan.FromMinutes(Math.Clamp(prefs.DedupeCooldownMinutes, 1, 240));
        if (_dedupeCache.TryGetValue(key, out var last) && (DateTime.UtcNow - last) < cooldown)
        {
            return null;
        }

        _dedupeCache[key] = DateTime.UtcNow;

        var alert = new AlertItem
        {
            Timestamp = DateTime.Now,
            PrinterId = printerId,
            PrinterName = printerName,
            Category = category,
            Severity = severity,
            Description = description,
            DedupeKey = key,
            IsDemo = isDemo,
            IsAcknowledged = false
        };

        _repo.Insert(alert);
        _logger.Info("Alerts", $"[{severity}] {printerName}: {description}");
        AlertRaised?.Invoke(alert);
        return alert;
    }

    private static bool ShouldNotifyCategory(AlertCategory category, NotificationPreferences prefs) => category switch
    {
        AlertCategory.Disconnected => prefs.NotifyOnDisconnect,
        AlertCategory.PrintFailed => prefs.NotifyOnPrintFailed,
        AlertCategory.PrintPaused => prefs.NotifyOnPrintPaused,
        AlertCategory.JobCompleted => prefs.NotifyOnJobCompleted,
        AlertCategory.AbnormalTemperature => prefs.NotifyOnAbnormalTemp,
        AlertCategory.LowStock => prefs.NotifyOnLowStock,
        AlertCategory.MaintenanceDue => prefs.NotifyOnMaintenanceDue,
        _ => true
    };
}
