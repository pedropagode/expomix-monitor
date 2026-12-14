using CommunityToolkit.Mvvm.ComponentModel;

namespace BambuMonitor.Models;

public enum StockAlertLevel
{
    Normal,
    LowStock,
    AlmostEmpty,
    OutOfStock
}

public partial class FilamentRollModel : ObservableObject
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");

    [ObservableProperty] private string catalogSku = string.Empty;
    [ObservableProperty] private string catalogLine = string.Empty;
    [ObservableProperty] private string material = "PLA";
    [ObservableProperty] private string colorName = "Preto";
    [ObservableProperty] private string colorHex = "#222222";
    [ObservableProperty] private string brand = "Genérico";
    [ObservableProperty] private double initialGramsPerRoll = 1000.0;
    [ObservableProperty] private double remainingGrams = 1000.0;
    [ObservableProperty] private int rollsCount = 1;
    [ObservableProperty] private double pricePerKg;
    [ObservableProperty] private double diameterMm = 1.75;
    [ObservableProperty] private DateTime acquiredDate = DateTime.Today;
    [ObservableProperty] private string notes = string.Empty;
    [ObservableProperty] private double lowStockThresholdGrams = 250.0;
    [ObservableProperty] private bool isDemo;

    public StockAlertLevel AlertLevel
    {
        get
        {
            if (RemainingGrams <= 0 || RollsCount <= 0) return StockAlertLevel.OutOfStock;
            if (RemainingGrams <= 100) return StockAlertLevel.AlmostEmpty;
            if (RemainingGrams <= LowStockThresholdGrams) return StockAlertLevel.LowStock;
            return StockAlertLevel.Normal;
        }
    }

    public string AlertBadge => AlertLevel switch
    {
        StockAlertLevel.OutOfStock => "Indisponível — Repor",
        StockAlertLevel.AlmostEmpty => "Rolo quase no fim",
        StockAlertLevel.LowStock => "Estoque baixo",
        _ => "Disponível"
    };

    public string SummaryLine => $"{Material} | {ColorName.ToUpperInvariant()} | {ColorHex.ToUpperInvariant()} | {RemainingGrams:0} g | {RollsCount} {(RollsCount == 1 ? "rolo" : "rolos")}";

    public double TotalValueBrl => (RemainingGrams / 1000.0) * PricePerKg;

    public void NotifyDerived()
    {
        OnPropertyChanged(nameof(AlertLevel));
        OnPropertyChanged(nameof(AlertBadge));
        OnPropertyChanged(nameof(SummaryLine));
        OnPropertyChanged(nameof(TotalValueBrl));
    }
}

public class ColorMatchSuggestion
{
    public FilamentRollModel Roll { get; set; } = new();
    public double ColorDistance { get; set; }
    public double SimilarityPercent { get; set; }
    public string CompatibilityNote { get; set; } = string.Empty;
}
