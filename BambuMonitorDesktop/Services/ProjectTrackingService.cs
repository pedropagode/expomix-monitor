using System.Collections.ObjectModel;
using BambuMonitor.Data.Repositories;
using BambuMonitor.Models;

namespace BambuMonitor.Services;

/// <summary>
/// Acompanha as impressoras em tempo real e contabiliza peças nos projetos vinculados:
/// impressão concluída sem erro → soma ao lote; falha/cancelamento → registra e NÃO soma.
/// Ajustes manuais (+/−) e desfazer ficam registrados no histórico do projeto.
/// </summary>
public sealed class ProjectTrackingService
{
    private const string StoreKey = "projects";
    private const int MaxLogEntries = 300;

    private readonly AppWorkspaceStore _store;
    private readonly JsonStoreRepository _json;
    private bool _started;
    private DateTime _lastSave = DateTime.MinValue;
    private bool _dirty;

    public ObservableCollection<ProjectModel> Projects { get; } = [];

    private readonly JobRecorderService _recorder;

    public ProjectTrackingService(AppWorkspaceStore store, JsonStoreRepository json, JobRecorderService recorder)
    {
        _store = store;
        _json = json;
        _recorder = recorder;
    }

    public void Start()
    {
        if (_started) return;
        _started = true;

        var list = _json.Load<List<ProjectModel>>(StoreKey, () => []);
        var removed = list.RemoveAll(IsUntouchedExample);
        foreach (var p in list) Projects.Add(p);
        if (removed > 0) Save();

        _store.StateTicked += OnTick;
        _recorder.JobEnded += OnJobEnded;
        OnTick();
    }

    private static bool IsUntouchedExample(ProjectModel project) =>
        project.Name == "Arara CARREFOUR" && project.ClientName == "Carrefour" &&
        project.PrintLinks.Count == 0 && project.Log.Count == 0 && string.IsNullOrWhiteSpace(project.Notes) &&
        project.PiecesPerPlate == 8 && project.GramsPerPiece == 29.94 && project.PricePerKg == 89.37 &&
        project.TimePerPlateText == "09:07:00" && project.Lots.Count == 2 &&
        project.Lots[0] is { Name: "Loja 1", Quantity: 76, Ready: 77 } &&
        project.Lots[1] is { Name: "Loja 2", Quantity: 70, Ready: 63 };

    public void ReloadFromDatabase()
    {
        Projects.Clear();
        foreach (var project in _json.Load<List<ProjectModel>>(StoreKey, () => [])) Projects.Add(project);
    }

    public void Save()
    {
        if (!_started) return;
        _json.Save(StoreKey, Projects.ToList());
        _dirty = false;
        _lastSave = DateTime.Now;
    }

    // ------------------------------------------------------------------ Tempo real

    private void OnTick()
    {
        RefreshLiveState();
        if (_dirty && (DateTime.Now - _lastSave).TotalSeconds > 5) Save();
    }

    private void OnJobEnded(PrinterModel printer, string jobName, JobOutcome outcome)
    {
        foreach (var project in Projects)
        {
            foreach (var link in project.PrintLinks.Where(l => l.IsActive && l.PrinterId == printer.Id))
            {
                if (!string.IsNullOrWhiteSpace(link.FileFilter) &&
                    jobName.IndexOf(link.FileFilter.Trim(), StringComparison.OrdinalIgnoreCase) < 0)
                    continue;

                var lot = project.Lots.FirstOrDefault(l => l.Id == link.LotId) ?? project.Lots.FirstOrDefault();
                if (lot == null) continue;

                if (outcome == JobOutcome.Completed)
                {
                    int n = Math.Max(0, link.PiecesPerJob);
                    lot.Ready += n;
                    link.JobsCounted++;
                    AddLog(project, new ProjectLogEntry
                    {
                        Kind = "OK", Delta = n, LotId = lot.Id, LotName = lot.Name,
                        PrinterName = printer.Name, JobName = jobName,
                        Text = $"Concluída sem erros — {n} peça(s) somadas ao lote \"{lot.Name}\"."
                    });
                    _store.NotifyToast($"{project.Name}: +{n} peças em \"{lot.Name}\" ({printer.Name}).");
                }
                else
                {
                    link.JobsFailed++;
                    string why = outcome == JobOutcome.Failed ? "Falha" : "Interrompida";
                    AddLog(project, new ProjectLogEntry
                    {
                        Kind = "Falha", Delta = 0, LotId = lot.Id, LotName = lot.Name,
                        PrinterName = printer.Name, JobName = jobName,
                        Text = $"{why} — não contabilizada. Use − / + se parte das peças saiu boa."
                    });
                    _store.NotifyToast($"{project.Name}: impressão {why.ToLowerInvariant()} em {printer.Name} (não contabilizada).", true);
                }
            }
        }
        _dirty = true;
        Save();
    }

    private void RefreshLiveState()
    {
        foreach (var project in Projects)
        {
            foreach (var link in project.PrintLinks)
            {
                var printer = _store.Printers.FirstOrDefault(p => p.Id == link.PrinterId);
                link.PrinterName = printer?.Name ?? "(impressora removida)";
                link.LotName = project.Lots.FirstOrDefault(l => l.Id == link.LotId)?.Name ?? "—";
                if (printer == null)
                {
                    link.LiveStatus = "—"; link.IsPrintingNow = false; link.LiveProgress = 0; link.LiveJob = "—"; link.LiveDetail = string.Empty;
                    continue;
                }
                link.LiveStatus = printer.StatusLabel;
                link.IsPrintingNow = printer.Status is PrinterStatus.Printing or PrinterStatus.Preparing or PrinterStatus.Paused;
                link.LiveProgress = printer.ProgressPercent ?? 0;
                link.LiveJob = string.IsNullOrWhiteSpace(printer.CurrentJobName) ? "—" : printer.CurrentJobName;
                link.LiveDetail = link.IsPrintingNow
                    ? $"{link.LiveProgress:0}%" + (printer.RemainingMinutes is int m ? $" · restam {PrinterModel.FormatMinutes(m)}" : "")
                    : string.Empty;
            }
        }
    }

    // ------------------------------------------------------------------ Ajustes

    private static void AddLog(ProjectModel project, ProjectLogEntry entry)
    {
        project.Log.Insert(0, entry);
        while (project.Log.Count > MaxLogEntries) project.Log.RemoveAt(project.Log.Count - 1);
    }

    public void Adjust(ProjectModel project, ProjectLot lot, int delta, string reason)
    {
        using var change = ChangeJournal.Begin("Ajustar quantidade do lote");
        if (delta == 0) return;
        int before = lot.Ready;
        lot.Ready = Math.Max(0, lot.Ready + delta);
        int applied = lot.Ready - before;
        if (applied == 0) return;
        App.Accounts?.Audit($"Ajustou '{lot.Name}' em '{project.Name}' · {before} → {lot.Ready} peças prontas.");

        AddLog(project, new ProjectLogEntry
        {
            Kind = "Ajuste", Delta = applied, LotId = lot.Id, LotName = lot.Name,
            Text = $"{reason} ({(applied > 0 ? "+" : "")}{applied} em \"{lot.Name}\")."
        });
        Save();
    }

    public void Revert(ProjectModel project, ProjectLogEntry entry)
    {
        using var change = ChangeJournal.Begin("Reverter lançamento do lote");
        if (!entry.CanRevert) return;
        var lot = project.Lots.FirstOrDefault(l => l.Id == entry.LotId);
        if (lot != null) lot.Ready = Math.Max(0, lot.Ready - entry.Delta);
        entry.Reverted = true;
        entry.OnPropertyChangedExternal();
        Save();
    }
}
