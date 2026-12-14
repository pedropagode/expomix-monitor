using System.Text.Json.Serialization;
using CommunityToolkit.Mvvm.ComponentModel;

namespace BambuMonitor.Models;

/// <summary>
/// Item de desgaste/manutenção com saúde em %: lâmina do cortador, lubrificação por eixo e limpezas regulares.
/// Intervalos são configuráveis (não são valores oficiais do fabricante).
/// </summary>
public partial class ComponentHealthItem : ObservableObject
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public string PrinterId { get; set; } = string.Empty;
    public string Key { get; set; } = string.Empty;
    public string Group { get; set; } = string.Empty;

    [ObservableProperty] private string title = string.Empty;
    [ObservableProperty] private string notes = string.Empty;

    [ObservableProperty] private double intervalHours;
    [ObservableProperty] private int intervalDays;
    [ObservableProperty] private int intervalCuts;
    /// <summary>Limite opcional de percurso em metros; zero desativa o critério.</summary>
    [ObservableProperty] private double intervalDistanceMeters;
    /// <summary>Usado só quando o arquivo do trabalho ainda não foi analisado.</summary>
    [ObservableProperty] private int cutsPerJob = 2;

    [NotifyPropertyChangedFor(nameof(LastDoneDisplay))]
    [ObservableProperty] private DateTime lastDoneAt = DateTime.Now;
    [ObservableProperty] private double lastDoneHours;
    [ObservableProperty] private double lastDoneDistanceMillimeters;
    public bool AxisServiceRecorded { get; set; }
    public AxisServiceSnapshot? PreviousAxisService { get; set; }
    public bool AxisBaselineCleared { get; set; }
    [ObservableProperty] private DateTime? scheduledFor;

    // ---- estado calculado (não persistido) ----
    [ObservableProperty] [property: JsonIgnore] private double currentHours;
    [ObservableProperty] [property: JsonIgnore] private int cutsSince;
    [ObservableProperty] [property: JsonIgnore] private string cutsDetail = string.Empty;
    [ObservableProperty] [property: JsonIgnore] private double healthPercent = 100;
    [ObservableProperty] [property: JsonIgnore] private MaintenanceDueStatus status = MaintenanceDueStatus.Ok;
    [ObservableProperty] [property: JsonIgnore] private string statusLabel = "Em dia";
    [ObservableProperty] [property: JsonIgnore] private string detail = string.Empty;
    [ObservableProperty] [property: JsonIgnore] private string scheduleText = "Sem agendamento";
    [ObservableProperty] [property: JsonIgnore] private string scheduleInput = string.Empty;
    [ObservableProperty] [property: JsonIgnore] private bool isEditing;
    [ObservableProperty] [property: JsonIgnore] private string printerName = string.Empty;
    [ObservableProperty] [property: JsonIgnore] private bool isDemo;

    [JsonIgnore] public bool IsCutter => Key == "cutter";
    [JsonIgnore] public bool IsAxisLubrication => Key == "lube-x" || Key == "lube-y" || Key == "lube-z";
    [JsonIgnore] public string LastDoneDisplay => LastDoneAt == default ? "Sem lubrificação registrada" : $"Última: {LastDoneAt:dd/MM/yyyy}";
    [JsonIgnore] public bool CanUndoAxisService => IsAxisLubrication && PreviousAxisService != null;

    public void NotifyAxisServiceChanged()
    {
        OnPropertyChanged(nameof(LastDoneDisplay));
        OnPropertyChanged(nameof(CanUndoAxisService));
    }
}

public sealed class ComponentGroup
{
    public string Name { get; init; } = string.Empty;
    public System.Collections.ObjectModel.ObservableCollection<ComponentHealthItem> Items { get; } = [];
}

public sealed record AxisServiceSnapshot(DateTime At, double Hours, double Distance, bool Recorded, bool BaselineCleared, DateTime? ScheduledFor);
