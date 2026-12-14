using System.Text.Json.Serialization;

namespace BambuMonitor.Models;

/// <summary>Resultado da leitura de um arquivo de impressão (.gcode.3mf / .gcode) da Bambu.</summary>
public class GcodeAnalysis
{
    public string Key { get; set; } = string.Empty;
    public string FileName { get; set; } = string.Empty;
    /// <summary>Nome do trabalho informado pela telemetria; pode diferir do nome do arquivo no FTPS.</summary>
    public string AssociatedJobName { get; set; } = string.Empty;
    public string JobId { get; set; } = string.Empty;
    public string PrinterId { get; set; } = string.Empty;
    /// <summary>Trocas de filamento encontradas no G-code (M620 S?A).</summary>
    public int FilamentChanges { get; set; }
    /// <summary>Cortes do filamento: cada troca de cor da AMS corta o filamento atual.</summary>
    public int Cuts { get; set; }
    public int Layers { get; set; }
    public int Colors { get; set; }
    public int ParserVersion { get; set; }
    public bool FilamentEstimated { get; set; }
    public List<FilamentUsage> FilamentUsage { get; set; } = [];
    public string? PlateFileName { get; set; }
    public bool AccountingPlateConfirmed { get; set; } = true;
    public double TotalGrams { get; set; }
    /// <summary>Distância acumulada dos movimentos G0/G1 e arcos XY G2/G3 com I/J, em milímetros.</summary>
    public double AxisXMillimeters { get; set; }
    public double AxisYMillimeters { get; set; }
    public double AxisZMillimeters { get; set; }
    public string Source { get; set; } = string.Empty;
    /// <summary>Cópia local do arquivo fatiado para reabertura no Bambu Studio.</summary>
    public string LocalFilePath { get; set; } = string.Empty;
    public string PreviewImagePath { get; set; } = string.Empty;
    public DateTime AnalyzedAt { get; set; } = DateTime.Now;

    [JsonIgnore] public string AnalyzedAtDisplay => AnalyzedAt.ToString("dd/MM/yyyy HH:mm");
    [JsonIgnore] public string Summary => $"{Cuts} cortes · {Colors} cor(es)" + (Layers > 0 ? $" · {Layers} camadas" : "") +
        (TotalGrams > 0 ? $" · {TotalGrams:0.0} g" : " · consumo não informado") +
        $" · X {AxisXMillimeters/1000:0.##}m / Y {AxisYMillimeters/1000:0.##}m / Z {AxisZMillimeters/1000:0.##}m";
}
