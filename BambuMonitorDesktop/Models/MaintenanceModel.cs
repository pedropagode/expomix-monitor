using CommunityToolkit.Mvvm.ComponentModel;

namespace BambuMonitor.Models;

public enum MaintenanceDueStatus
{
    Ok,
    DueSoon,
    Overdue
}

public partial class MaintenanceTask : ObservableObject
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    [ObservableProperty] private string printerId = string.Empty;
    [ObservableProperty] private string printerName = "Todas / Geral";
    [ObservableProperty] private string title = "Limpeza da mesa";
    [ObservableProperty] private string category = "Limpeza da mesa";
    [ObservableProperty] private int intervalDays = 14;
    [ObservableProperty] private int intervalPrintHours = 50;
    [ObservableProperty] private DateTime? lastExecutedAt;
    [ObservableProperty] private double lastExecutedPrintHours;
    [ObservableProperty] private double currentPrinterHours;
    [ObservableProperty] private string notes = string.Empty;
    [ObservableProperty] private bool isDemo;

    public DateTime? NextDueDate => LastExecutedAt?.AddDays(Math.Max(1, IntervalDays));
    public double NextDuePrintHours => LastExecutedPrintHours + Math.Max(1, IntervalPrintHours);

    public MaintenanceDueStatus DueStatus
    {
        get
        {
            var daysOverdue = NextDueDate.HasValue && DateTime.Now >= NextDueDate.Value;
            var hoursOverdue = IntervalPrintHours > 0 && CurrentPrinterHours >= NextDuePrintHours;
            if (daysOverdue || hoursOverdue) return MaintenanceDueStatus.Overdue;

            var daysSoon = NextDueDate.HasValue && (NextDueDate.Value - DateTime.Now).TotalDays <= 3;
            var hoursSoon = IntervalPrintHours > 0 && (NextDuePrintHours - CurrentPrinterHours) <= 5;
            if (daysSoon || hoursSoon) return MaintenanceDueStatus.DueSoon;

            return MaintenanceDueStatus.Ok;
        }
    }

    public string DueLabel => DueStatus switch
    {
        MaintenanceDueStatus.Overdue => "Vencida",
        MaintenanceDueStatus.DueSoon => "Próxima do vencimento",
        _ => "Em dia"
    };

    public string NextDueDisplay
    {
        get
        {
            var datePart = NextDueDate.HasValue ? NextDueDate.Value.ToString("dd/MM/yyyy") : "Não executada";
            var hrsPart = IntervalPrintHours > 0 ? $"{NextDuePrintHours:0.#}h" : "—";
            return $"{datePart} ou {hrsPart}";
        }
    }

    public void NotifyDerived()
    {
        OnPropertyChanged(nameof(NextDueDate));
        OnPropertyChanged(nameof(NextDuePrintHours));
        OnPropertyChanged(nameof(DueStatus));
        OnPropertyChanged(nameof(DueLabel));
        OnPropertyChanged(nameof(NextDueDisplay));
    }
}
