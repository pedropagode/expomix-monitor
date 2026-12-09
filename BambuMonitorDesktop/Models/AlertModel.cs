using CommunityToolkit.Mvvm.ComponentModel;

namespace BambuMonitor.Models;

public enum AlertSeverity
{
    Info,
    Warning,
    Critical
}

public enum AlertCategory
{
    Disconnected,
    PrintFailed,
    PrintPaused,
    JobCompleted,
    AbnormalTemperature,
    LowStock,
    MaintenanceDue,
    CommFailed
}

public partial class AlertItem : ObservableObject
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public DateTime Timestamp { get; set; } = DateTime.Now;
    public string PrinterId { get; set; } = string.Empty;
    public string PrinterName { get; set; } = string.Empty;
    public AlertCategory Category { get; set; }
    public AlertSeverity Severity { get; set; } = AlertSeverity.Warning;
    public string Description { get; set; } = string.Empty;
    public string DedupeKey { get; set; } = string.Empty;
    public bool IsDemo { get; set; }

    [ObservableProperty] private bool isAcknowledged;

    public string CategoryLabel => Category switch
    {
        AlertCategory.Disconnected => "Desconectada",
        AlertCategory.PrintFailed => "Falha na impressão",
        AlertCategory.PrintPaused => "Impressão pausada",
        AlertCategory.JobCompleted => "Trabalho concluído",
        AlertCategory.AbnormalTemperature => "Temperatura anormal",
        AlertCategory.LowStock => "Estoque baixo",
        AlertCategory.MaintenanceDue => "Manutenção vencida",
        AlertCategory.CommFailed => "Falha de comunicação",
        _ => "Alerta"
    };

    public string SeverityLabel => Severity switch
    {
        AlertSeverity.Critical => "Crítico",
        AlertSeverity.Warning => "Atenção",
        _ => "Informativo"
    };
}
