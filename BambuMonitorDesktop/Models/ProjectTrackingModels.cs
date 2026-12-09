using System.Text.Json.Serialization;
using CommunityToolkit.Mvvm.ComponentModel;

namespace BambuMonitor.Models;

/// <summary>
/// Vínculo entre uma impressora (e, opcionalmente, um nome de arquivo) e um lote de um projeto.
/// Quando uma impressão dessa impressora termina SEM erros, as peças são somadas ao lote automaticamente.
/// </summary>
public partial class ProjectPrintLink : ObservableObject
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public string PrinterId { get; set; } = string.Empty;
    public string LotId { get; set; } = string.Empty;
    public DateTime LinkedAt { get; set; } = DateTime.Now;

    [ObservableProperty] private bool isActive = true;
    /// <summary>Se preenchido, só conta impressões cujo nome de arquivo contenha este texto.</summary>
    [ObservableProperty] private string fileFilter = string.Empty;
    [ObservableProperty] private int piecesPerJob = 8;
    [ObservableProperty] private int jobsCounted;
    [ObservableProperty] private int jobsFailed;

    // ---- estado ao vivo (não persistido) ----
    [ObservableProperty] [property: JsonIgnore] private string printerName = "—";
    [ObservableProperty] [property: JsonIgnore] private string lotName = "—";
    [ObservableProperty] [property: JsonIgnore] private string liveStatus = "—";
    [ObservableProperty] [property: JsonIgnore] private string liveJob = "—";
    [ObservableProperty] [property: JsonIgnore] private double liveProgress;
    [ObservableProperty] [property: JsonIgnore] private bool isPrintingNow;
    [ObservableProperty] [property: JsonIgnore] private string liveDetail = string.Empty;
}

public partial class ProjectLogEntry : ObservableObject
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public DateTime Timestamp { get; set; } = DateTime.Now;
    public string LotId { get; set; } = string.Empty;
    public string LotName { get; set; } = string.Empty;
    public string PrinterName { get; set; } = string.Empty;
    public string JobName { get; set; } = string.Empty;
    /// <summary>OK, Falha ou Ajuste</summary>
    public string Kind { get; set; } = "OK";
    public int Delta { get; set; }
    public string Text { get; set; } = string.Empty;

    [ObservableProperty] private bool reverted;

    public void OnPropertyChangedExternal() => OnPropertyChanged(nameof(CanRevert));

    [JsonIgnore] public string TimeDisplay => Timestamp.ToString("dd/MM HH:mm");
    [JsonIgnore] public string DeltaDisplay => Delta > 0 ? $"+{Delta}" : Delta.ToString();
    [JsonIgnore] public bool CanRevert => Delta != 0 && !Reverted;
    [JsonIgnore] public string KindColorKey => Kind switch { "OK" => "StatusOnline", "Falha" => "StatusError", _ => "StatusPaused" };
}
