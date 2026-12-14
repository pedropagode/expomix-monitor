using CommunityToolkit.Mvvm.ComponentModel;

namespace BambuMonitor.Models;

public enum PrinterStatus
{
    Disconnected,
    Connecting,
    WaitingData,
    AuthRequired,
    CommFailed,
    Idle,
    Preparing,
    Printing,
    Paused,
    Fault
}

public enum LanConnectionState
{
    Disconnected,
    Connecting,
    Connected,
    AuthRequired,
    CommFailed,
    WaitingData
}

public partial class AmsSlotModel : ObservableObject
{
    [ObservableProperty] private int slotIndex;
    public string SlotLabel => SlotIndex == 255 ? "Rolo externo" : $"Slot {SlotIndex}";
    [ObservableProperty] private string material = string.Empty;
    [ObservableProperty] private string colorName = string.Empty;
    public string? ReportedColorHex { get; set; }
    [ObservableProperty] private string colorHex = "#6B7280";
    [ObservableProperty] private int? remainingPercent;
    [ObservableProperty] private bool isActive;
    [ObservableProperty] private bool isAvailable;
}

public partial class TelemetryPoint : ObservableObject
{
    public DateTime Timestamp { get; set; }
    public double? NozzleTemp { get; set; }
    public double? BedTemp { get; set; }
    public double? Progress { get; set; }
}

public class PrinterEventRecord
{
    public long Id { get; set; }
    public string PrinterId { get; set; } = string.Empty;
    public string PrinterName { get; set; } = string.Empty;
    public DateTime Timestamp { get; set; } = DateTime.Now;
    public string EventType { get; set; } = "Info"; // Connection, PrintStart, Pause, Resume, Complete, Fault, Maintenance
    public string Description { get; set; } = string.Empty;
    public bool IsDemo { get; set; }
}

public partial class PrinterModel : ObservableObject
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");

    [ObservableProperty] private string name = "Bambu A1";
    [ObservableProperty] private string tagCode = string.Empty;
    [ObservableProperty] private string model = "Bambu Lab A1";
    [ObservableProperty] private string ipAddress = string.Empty;
    [ObservableProperty] private string serialNumber = string.Empty;
    [ObservableProperty] private string encryptedAccessCode = string.Empty;
    [ObservableProperty] private string connectionType = "LAN (MQTT/TLS)";
    [ObservableProperty] private string accentColorHex = "#3B82F6";

    [ObservableProperty] private bool isDemo;
    [ObservableProperty] private bool isMonitoringEnabled = true;
    [ObservableProperty] private bool notificationsEnabled = true;

    // Cost & defaults
    [ObservableProperty] private double defaultFilamentCostPerKg = 110.0;
    [ObservableProperty] private string defaultMaterial = "PLA";
    [ObservableProperty] private double powerWatts = 120.0;

    // Alert thresholds (configurable per printer)
    [ObservableProperty] private int disconnectAlertSeconds = 60;
    [ObservableProperty] private int pauseAlertMinutes = 20;
    [ObservableProperty] private double maxNozzleTempAlert = 305.0;
    [ObservableProperty] private double maxBedTempAlert = 105.0;
    [ObservableProperty] private int defaultMaintenanceIntervalDays = 15;
    [ObservableProperty] private int defaultMaintenanceIntervalHours = 50;

    // Live runtime state (never fabricated when missing from real telemetry)
    [ObservableProperty] private PrinterStatus status = PrinterStatus.Disconnected;
    [ObservableProperty] private LanConnectionState lanState = LanConnectionState.Disconnected;
    [ObservableProperty] private string statusLabel = "Desconectada";
    [ObservableProperty] private string lanStateLabel = "Desconectado";
    [ObservableProperty] private string currentJobName = "—";
    [ObservableProperty] private string currentGcodeFileName = string.Empty;
    [ObservableProperty] private string currentJobPreviewPath = string.Empty;
    [ObservableProperty] private int? progressPercent;
    [ObservableProperty] private double? nozzleTemp;
    [ObservableProperty] private double? nozzleTargetTemp;
    [ObservableProperty] private double? bedTemp;
    [ObservableProperty] private double? bedTargetTemp;
    [ObservableProperty] private int? remainingMinutes;
    [ObservableProperty] private int? elapsedMinutes;
    [ObservableProperty] private int? speedPercent;
    [ObservableProperty] private double? coolingFanPercent;
    [ObservableProperty] private double? auxiliaryFanPercent;
    [ObservableProperty] private double? heatbreakFanPercent;
    [ObservableProperty] private string? activeMaterial;
    [ObservableProperty] private string? activeColorHex;
    [ObservableProperty] private double? estimatedJobFilamentGrams;
    [ObservableProperty] private bool isConsumptionEstimated = true;
    [ObservableProperty] private DateTime? lastCommunicationUtc;
    [ObservableProperty] private string lastCommunicationDisplay = "Nunca";
    [ObservableProperty] private string? lastErrorDetail;
    // Sinal transitório para registrar uma falha de trabalho sem manter a impressora em estado Fault.
    [ObservableProperty] private bool pendingFailedJob;
    // Sinal transitório: FINISH explícito confirma conclusão mesmo se o último progresso estiver atrasado.
    [ObservableProperty] private bool pendingCompletedJob;
    [ObservableProperty] private int? currentLayer;
    [ObservableProperty] private int? totalLayers;

    // Cumulative runtime stats
    [ObservableProperty] private double totalPrintHours;
    [ObservableProperty] private int totalCompletedJobs;
    [ObservableProperty] private int totalFailedJobs;

    public List<AmsSlotModel> AmsSlots { get; set; } = [];
    public List<TelemetryPoint> RecentTelemetry { get; set; } = [];

    // Helper display properties
    public string StatusBadgeColor => Status switch
    {
        PrinterStatus.Printing or PrinterStatus.Preparing => "StatusOnline",
        PrinterStatus.Idle => "StatusIdle",
        PrinterStatus.Paused => "StatusPaused",
        PrinterStatus.WaitingData => "StatusOnline",
        PrinterStatus.Fault or PrinterStatus.CommFailed or PrinterStatus.AuthRequired => "StatusError",
        _ => "StatusOffline"
    };

    public string NozzleDisplay => NozzleTemp.HasValue
        ? (NozzleTargetTemp.HasValue && NozzleTargetTemp > 0 ? $"{NozzleTemp:0.#} / {NozzleTargetTemp:0} °C" : $"{NozzleTemp:0.#} °C")
        : "—";

    public string BedDisplay => BedTemp.HasValue
        ? (BedTargetTemp.HasValue && BedTargetTemp > 0 ? $"{BedTemp:0.#} / {BedTargetTemp:0} °C" : $"{BedTemp:0.#} °C")
        : "—";

    public string ProgressDisplay => ProgressPercent.HasValue ? $"{ProgressPercent.Value}%" : "—";

    public string RemainingDisplay => RemainingMinutes.HasValue
        ? FormatMinutes(RemainingMinutes.Value)
        : "—";

    public string ElapsedDisplay => ElapsedMinutes.HasValue
        ? FormatMinutes(ElapsedMinutes.Value)
        : "—";

    public bool HasAccessCode => !string.IsNullOrWhiteSpace(EncryptedAccessCode);

    public void RefreshFormattedFields()
    {
        OnPropertyChanged(nameof(StatusBadgeColor));
        OnPropertyChanged(nameof(NozzleDisplay));
        OnPropertyChanged(nameof(BedDisplay));
        OnPropertyChanged(nameof(ProgressDisplay));
        OnPropertyChanged(nameof(RemainingDisplay));
        OnPropertyChanged(nameof(ElapsedDisplay));
        OnPropertyChanged(nameof(HasAccessCode));
    }

    public override string ToString() => string.IsNullOrWhiteSpace(Name) ? Model : Name;

    public static string FormatMinutes(int totalMinutes)
    {
        if (totalMinutes <= 0) return "0 min";
        var h = totalMinutes / 60;
        var m = totalMinutes % 60;
        return h > 0 ? $"{h}h {m:00}m" : $"{m} min";
    }
}
