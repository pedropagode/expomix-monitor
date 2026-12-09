namespace BambuMonitor.Models;

public class EnergyUsageDay
{
    public double OnSeconds { get; set; }
    public double PrintSeconds { get; set; }
    /// <summary>Energia estimada acumulada em Wh, calculada no momento de cada amostra.</summary>
    public double PrintWattHours { get; set; }
    public double IdleWattHours { get; set; }
}

public class EnergyStoreData
{
    /// <summary>printerId → (yyyy-MM-dd → uso do dia)</summary>
    public Dictionary<string, Dictionary<string, EnergyUsageDay>> Printers { get; set; } = new();
}

public sealed class PrinterEnergyRow
{
    public string PrinterName { get; init; } = string.Empty;
    public bool IsDemo { get; init; }
    public double OnHoursToday { get; init; }
    public double PrintHoursToday { get; init; }
    public double KwhToday { get; init; }
    public double CostToday { get; init; }
    public double OnHoursMonth { get; init; }
    public double PrintHoursMonth { get; init; }
    public double KwhMonth { get; init; }
    public double CostMonth { get; init; }
    public string DisplayName => IsDemo ? PrinterName + " (DEMO)" : PrinterName;
}
