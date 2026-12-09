using System.Collections.ObjectModel;
using System.Text.Json.Serialization;
using CommunityToolkit.Mvvm.ComponentModel;

namespace BambuMonitor.Models;

/// <summary>Lote de peças (ex.: "Loja 1") com quantidade pedida e quantidade já pronta.</summary>
public partial class ProjectLot : ObservableObject
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    [ObservableProperty] private string name = "Lote";
    [ObservableProperty] private int quantity;
    [ObservableProperty] private int ready;
}

/// <summary>
/// Projeto de produção. Reproduz a lógica da planilha "Arara CARREFOUR":
/// placas = peças / peças por placa; tempo total = tempo por placa × placas; os primeiros X% do trabalho
/// rodam em velocidade padrão e o restante com velocidade aumentada; custo = peças por placa × g/peça × R$/kg.
/// </summary>
public partial class ProjectModel : ObservableObject
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");

    [ObservableProperty] private string name = "Novo projeto";
    [ObservableProperty] private string clientName = string.Empty;
    [ObservableProperty] private string notes = string.Empty;

    [ObservableProperty] private int piecesPerPlate = 8;
    /// <summary>Tempo de uma placa em hh:mm[:ss] (ex.: 09:07:00).</summary>
    [ObservableProperty] private string timePerPlateText = "09:07:00";
    [ObservableProperty] private double gramsPerPiece = 29.94;
    [ObservableProperty] private double pricePerKg = 89.37;
    /// <summary>Reserva de filamento, em % de UMA placa (a planilha usa 10%).</summary>
    [ObservableProperty] private double reservePercent = 10;

    [ObservableProperty] private int printerCount = 3;
    /// <summary>Parte inicial do trabalho (%) em velocidade padrão (a planilha usa 15%).</summary>
    [ObservableProperty] private double slowPhasePercent = 15;
    /// <summary>Velocidade após a base inferior, em % (a planilha usa 124).</summary>
    [ObservableProperty] private double speedBoostPercent = 124;

    [ObservableProperty] private double printerWatts = 0; // 0 = usar padrão das configurações
    [ObservableProperty] private bool includeEnergy = true;
    [ObservableProperty] private bool includeOperational = true;
    [ObservableProperty] private double marginPercent = 40;

    [ObservableProperty] private DateTime startDate = DateTime.Today;

    [ObservableProperty] private bool exportLightTheme = true;
    [ObservableProperty] private bool exportShowCosts;
    [ObservableProperty] private bool exportShowMargin;
    [ObservableProperty] private bool exportShowTimes = true;

    public ObservableCollection<ProjectLot> Lots { get; set; } = [];

    /// <summary>Impressoras vinculadas a este projeto (contabilização automática ao concluir sem erros).</summary>
    public ObservableCollection<ProjectPrintLink> PrintLinks { get; set; } = [];

    /// <summary>Histórico de contabilização (mais recente primeiro).</summary>
    public ObservableCollection<ProjectLogEntry> Log { get; set; } = [];

    [JsonIgnore]
    public double TimePerPlateHours => ProjectMath.ParseHours(TimePerPlateText);

    public static ProjectModel CreateFromSpreadsheetTemplate() => new()
    {
        Name = "Arara CARREFOUR",
        ClientName = "Carrefour",
        Lots =
        [
            new ProjectLot { Name = "Loja 1", Quantity = 76, Ready = 77 },
            new ProjectLot { Name = "Loja 2", Quantity = 70, Ready = 63 }
        ]
    };
}

public static class ProjectMath
{
    /// <summary>Aceita "9:07", "09:07:00", "9h07", "9,5" (horas decimais).</summary>
    public static double ParseHours(string? text)
    {
        if (string.IsNullOrWhiteSpace(text)) return 0;
        var t = text.Trim().ToLowerInvariant().Replace("h", ":").Replace("min", "").Replace("m", "");
        var parts = t.Split(':', StringSplitOptions.RemoveEmptyEntries);
        var pt = System.Globalization.CultureInfo.GetCultureInfo("pt-BR");
        if (parts.Length == 1)
            return double.TryParse(parts[0].Replace('.', ','), System.Globalization.NumberStyles.Float, pt, out var h) ? Math.Max(0, h) : 0;

        double hours = 0;
        if (double.TryParse(parts[0], out var hh)) hours += hh;
        if (parts.Length > 1 && double.TryParse(parts[1], out var mm)) hours += mm / 60.0;
        if (parts.Length > 2 && double.TryParse(parts[2], out var ss)) hours += ss / 3600.0;
        return Math.Max(0, hours);
    }

    /// <summary>Formato da planilha: "5 Dias 19 Horas e 0 Minutos".</summary>
    public static string FormatDuration(double hours)
    {
        if (hours <= 0) return "0 Dias 0 Horas e 0 Minutos";
        var totalMinutes = (int)Math.Round(hours * 60);
        var days = totalMinutes / (24 * 60);
        var h = totalMinutes / 60 % 24;
        var m = totalMinutes % 60;
        return $"{days} Dias {h} Horas e {m} Minutos";
    }

    public static string FormatShort(double hours)
    {
        if (hours <= 0) return "0 min";
        var totalMinutes = (int)Math.Round(hours * 60);
        var days = totalMinutes / (24 * 60);
        var h = totalMinutes / 60 % 24;
        var m = totalMinutes % 60;
        if (days > 0) return $"{days}d {h:00}h {m:00}min";
        return h > 0 ? $"{h}h {m:00}min" : $"{m} min";
    }
}

public sealed class ProjectCostSegment
{
    public string Label { get; init; } = string.Empty;
    public double Value { get; init; }
    public string Hex { get; init; } = "#22C55E";
    public string ValueDisplay => $"R$ {Value:N2}";
}

public sealed class ProjectLotProgress
{
    public string Name { get; init; } = string.Empty;
    public int Quantity { get; init; }
    public int Ready { get; init; }
    public int Missing { get; init; }
    public double Percent { get; init; }
    public string StatusText { get; init; } = string.Empty;
    public string Display => $"{Ready}/{Quantity}";
}

public sealed class ProjectTimeRow
{
    public string Label { get; init; } = string.Empty;
    public double Hours { get; init; }
    public double MaxHours { get; init; }
    public string Display { get; init; } = string.Empty;
}

/// <summary>Resultado calculado de um projeto (somente leitura, recriado a cada alteração).</summary>
public sealed class ProjectSummary
{
    public string Title { get; init; } = string.Empty;
    public string ClientName { get; init; } = string.Empty;
    public string DateDisplay { get; init; } = string.Empty;

    public int TotalPieces { get; init; }
    public double Plates { get; init; }
    public int PlatesRounded { get; init; }
    public int PiecesPerPlate { get; init; }
    public int PrinterCount { get; init; }

    public double Time100Hours { get; init; }
    public double TimeBoostSingleHours { get; init; }
    public double TimeStandardNHours { get; init; }
    public double TimeBoostNHours { get; init; }
    public string TimeBoostNDisplay { get; init; } = string.Empty;
    public string TimeBoostSingleDisplay { get; init; } = string.Empty;
    public string Time100Display { get; init; } = string.Empty;
    public string DeliveryDisplay { get; init; } = string.Empty;
    public string RemainingTimeDisplay { get; init; } = string.Empty;

    public double FilamentKg { get; init; }
    public double FilamentKgBase { get; init; }
    public double CostPerPlate { get; init; }
    public double FilamentCost { get; init; }
    public double EnergyKwh { get; init; }
    public double EnergyCost { get; init; }
    public double OperationalCost { get; init; }
    public double TotalCost { get; init; }
    public double SalePrice { get; init; }
    public double PricePerPiece { get; init; }
    public double Profit { get; init; }
    public double MarginPercent { get; init; }

    public int ReadyTotal { get; init; }
    public int MissingTotal { get; init; }
    public double ProgressPercent { get; init; }

    public bool LightTheme { get; init; }
    public bool ShowCosts { get; init; }
    public bool ShowMargin { get; init; }
    public bool ShowTimes { get; init; }

    public IReadOnlyList<ProjectCostSegment> CostSegments { get; init; } = [];
    public IReadOnlyList<ProjectLotProgress> Lots { get; init; } = [];
    public IReadOnlyList<ProjectTimeRow> TimeRows { get; init; } = [];

    public string TotalPiecesDisplay => $"{TotalPieces} peças";
    public string PlatesDisplay => $"{Plates:0.##} placas ({PiecesPerPlate} peças/placa)";
    public string FilamentDisplay => $"{FilamentKg:0.00} kg";
    public string SalePriceDisplay => $"R$ {SalePrice:N2}";
    public string PricePerPieceDisplay => $"R$ {PricePerPiece:N2}";
    public string TotalCostDisplay => $"R$ {TotalCost:N2}";
    public string ProfitDisplay => $"R$ {Profit:N2}";
    public string ProgressDisplay => $"{ProgressPercent:0}%";
    public string ReadyDisplay => $"{ReadyTotal} prontas · {(MissingTotal <= 0 ? "nenhuma faltando" : MissingTotal + " faltando")}";
}
