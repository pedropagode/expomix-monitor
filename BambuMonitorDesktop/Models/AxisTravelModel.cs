namespace BambuMonitor.Models;

/// <summary>Distância acumulada estimada a partir dos movimentos G0/G1 do G-code.</summary>
public sealed class AxisTravelCounter
{
    public string PrinterId { get; set; } = string.Empty;
    public string PrinterName { get; set; } = string.Empty;
    public string SerialNumber { get; set; } = string.Empty;
    public double XMillimeters { get; set; }
    public double YMillimeters { get; set; }
    public double ZMillimeters { get; set; }
    public int AnalyzedJobs { get; set; }
    // Tokens persistidos impedem que o mesmo trabalho seja somado novamente após reiniciar o app.
    public List<string> ProcessedJobTokens { get; set; } = [];
    public DateTime UpdatedAt { get; set; } = DateTime.Now;
}
