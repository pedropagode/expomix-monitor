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
    public double FilamentGrams { get; set; }
    public bool IsConsumptionEstimated { get; set; } = true;
    public double FilamentCostBrl { get; set; }
    public double EnergyCostBrl { get; set; }
    public double OperationalCostBrl { get; set; }
    public double TotalCostBrl => FilamentCostBrl + EnergyCostBrl + OperationalCostBrl;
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

    public string MeasurementSourceLabel => IsConsumptionEstimated ? "Estimado" : "Medido";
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
    public double TotalCostBrl => FilamentCostBrl + EnergyCostBrl + OperationalCostBrl;
    public bool HasEstimatedValues { get; set; }
}
