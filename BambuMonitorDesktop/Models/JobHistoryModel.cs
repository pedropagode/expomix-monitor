using CommunityToolkit.Mvvm.ComponentModel;

namespace BambuMonitor.Models;

public enum JobOutcome
{
    Running,
    Completed,
    Cancelled,
    Failed
}

public partial class PrintJobRecord : ObservableObject
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public string PrinterId { get; set; } = string.Empty;
    public string PrinterName { get; set; } = string.Empty;
    public string JobName { get; set; } = string.Empty;
    public string Material { get; set; } = "PLA";
    public string ColorHex { get; set; } = "#222222";
    public DateTime StartedAt { get; set; } = DateTime.Now;
    public DateTime? EndedAt { get; set; }
    public int DurationMinutes { get; set; }
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(FilamentDisplay), nameof(MeasurementSourceLabel))]
    private double filamentGrams;
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(MeasurementSourceLabel))]
    private string filamentSource = string.Empty;

    public string? FilamentSlotSnapshotJson { get; set; }
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasPendingFilamentCost), nameof(CostDisplay))]
    private string? filamentBreakdownJson;

    public bool HasPendingFilamentCost => FilamentBreakdownJson != null
        ? (System.Text.Json.JsonSerializer.Deserialize<List<FilamentCharge>>(FilamentBreakdownJson) ?? [])
            .Any(c => !c.PricePerKg.HasValue)
        : FilamentGrams > 0 && FilamentCostBrl <= 0;

    public string CostDisplay => HasPendingFilamentCost ? $"R$ {TotalCostBrl:0.00} (parcial)" : $"R$ {TotalCostBrl:0.00}";

    public double? AxisXMillimeters { get; set; }
    public double? AxisYMillimeters { get; set; }
    public double? AxisZMillimeters { get; set; }
    public string TravelDisplay => AxisXMillimeters.HasValue
        ? $"{AxisXMillimeters / 1000:0.###} / {AxisYMillimeters / 1000:0.###} / {AxisZMillimeters / 1000:0.###} m"
        : "Indisponível";
    public string FilamentDisplay => FilamentGrams > 0 ? $"{FilamentGrams:0.0##} g" : "Indisponível";
    public bool IsConsumptionEstimated { get; set; } = true;
    public double FilamentCostBrl { get; set; }
    public double EnergyCostBrl { get; set; }
    public double OperationalCostBrl { get; set; }
    public double TotalCostBrl => FilamentCostBrl + EnergyCostBrl;
    public JobOutcome Outcome { get; set; } = JobOutcome.Completed;
    public string Notes { get; set; } = string.Empty;
    public bool IsDemo { get; set; }

    public string OutcomeLabel => Outcome switch
    {
        JobOutcome.Completed => "Concluído",
        JobOutcome.Cancelled => "Cancelado",
        JobOutcome.Failed => "Falha",
        _ => "Em andamento"
    };

    public string MeasurementSourceLabel => FilamentGrams <= 0 ? "Indisponível" : FilamentSource switch
    {
        "file" => "Arquivo",
        "measured" => "Medido",
        "estimate" => "Estimado",
        _ => IsConsumptionEstimated ? "Estimado" : "Origem anterior"
    };
    public string DurationDisplay => PrinterModel.FormatMinutes(DurationMinutes);
}

public class ProductionCalendarDay
{
    public DateTime Date { get; set; }
    public bool IsCurrentMonth { get; set; }
    public int JobsCount { get; set; }
    public int CompletedCount { get; set; }
    public double TotalHours { get; set; }
    public double TotalGrams { get; set; }
    public double TotalCostBrl { get; set; }
    public string IntensityColorHex { get; set; } = "#1E293B";
    public string TooltipSummary => JobsCount == 0
        ? $"{Date:dd/MM/yyyy} · Sem impressões"
        : $"{Date:dd/MM/yyyy} · {JobsCount} trabalho(s) · {TotalHours:0.0}h · {TotalGrams:0}g · R$ {TotalCostBrl:0.00}";
}

public class PrinterCostBreakdown
{
    public string PrinterName { get; set; } = string.Empty;
    public int JobsCount { get; set; }
    public double TotalHours { get; set; }
    public double FilamentGrams { get; set; }
    public double FilamentCostBrl { get; set; }
    public double EnergyCostBrl { get; set; }
    public double OperationalCostBrl { get; set; }
    public double TotalCostBrl => FilamentCostBrl + EnergyCostBrl;
    public bool HasEstimatedValues { get; set; }
}
