using System.Collections.ObjectModel;
using System.Globalization;
using BambuMonitor.Data.Repositories;
using BambuMonitor.Models;

namespace BambuMonitor.Services;

public sealed class ComponentHealthService
{
    private const string StoreKey = "component-health";
    private readonly AppWorkspaceStore _store;
    private readonly JsonStoreRepository _json;
    private readonly AlertService _alerts;
    private readonly JobAnalysisService _analysis;
    private readonly AxisTravelService _axisTravel;
    private DateTime _lastEval = DateTime.MinValue;
    private bool _started;

    public ObservableCollection<ComponentHealthItem> Items { get; } = [];

    /// <summary>Disparado quando itens são criados/removidos (a interface precisa remontar os grupos).</summary>
    public event Action? StructureChanged;
    /// <summary>Disparado após recalcular a saúde (valores mudaram, estrutura não).</summary>
    public event Action? Recalculated;

    private static readonly (string Key, string Group, string Title, double Hours, int Days, int Cuts)[] Templates =
    [
        ("cutter", "Cortador de filamento", "Lâmina do cortador", 0, 0, 5000),
        ("lube-x", "Lubrificação por eixo", "Eixo X", 0, 0, 0),
        ("lube-y", "Lubrificação por eixo", "Eixo Y", 0, 0, 0),
        ("lube-z", "Lubrificação por eixo", "Eixo Z (fusos)", 0, 0, 0),
        ("clean-general", "Limpeza regular", "Limpeza geral (poeira e resíduos)", 20, 7, 0),
        ("clean-bed", "Limpeza regular", "Limpeza da mesa de impressão", 10, 3, 0),
        ("clean-nozzle", "Limpeza regular", "Bico e área do cortador", 30, 10, 0)
    ];

    public ComponentHealthService(AppWorkspaceStore store, JsonStoreRepository json, AlertService alerts, JobAnalysisService analysis, AxisTravelService axisTravel)
    {
        _analysis = analysis;
        _axisTravel = axisTravel;
        _store = store;
        _json = json;
        _alerts = alerts;
    }

    public void Start()
    {
        if (_started) return;
        _started = true;
        foreach (var i in _json.Load<List<ComponentHealthItem>>(StoreKey, () => [])) Items.Add(i);
        CorrectAccidentalAxisXReset();
        _analysis.Start();
        EnsureDefaults();
        RecalculateAll();

        _axisTravel.Changed += RecalculateAll;

        _store.CollectionsReloaded += () => { EnsureDefaults(); RecalculateAll(); };
        _store.StateTicked += () =>
        {
            if ((DateTime.Now - _lastEval).TotalSeconds >= 30) RecalculateAll();
        };
    }

    private void EnsureDefaults()
    {
        bool changed = false;
        var printerIds = _store.Printers.Select(p => p.Id).ToHashSet();

        foreach (var orphan in Items.Where(i => !printerIds.Contains(i.PrinterId)).ToList())
        {
            Items.Remove(orphan);
            changed = true;
        }

        foreach (var p in _store.Printers)
        {
            foreach (var t in Templates)
            {
                if (Items.Any(i => i.PrinterId == p.Id && i.Key == t.Key)) continue;
                Items.Add(new ComponentHealthItem
                {
                    PrinterId = p.Id,
                    Key = t.Key,
                    Group = t.Group,
                    Title = t.Title,
                    IntervalHours = t.Hours,
                    IntervalDays = t.Days,
                    IntervalCuts = t.Cuts,
                    IntervalDistanceMeters = t.Key switch { "lube-x" => 10000, "lube-y" => 10000, "lube-z" => 5000, _ => 0 },
                    LastDoneAt = t.Key == "cutter"
                        ? (_store.Jobs.Where(j => j.PrinterId == p.Id).Select(j => (DateTime?)j.StartedAt).Min() ?? DateTime.Now)
                        : DateTime.Now,
                    LastDoneHours = p.TotalPrintHours,
                    LastDoneDistanceMillimeters = 0,
                    Notes = "Intervalo estimado e configurável — não é um valor oficial do fabricante. Percurso obtido do G-code quando disponível."
                });
                changed = true;
            }
        }

        // Migra os três eixos existentes sem limite para um ponto de partida configurável.
        foreach (var item in Items.Where(i => i.IsAxisLubrication && i.IntervalDistanceMeters <= 0))
        {
            item.IntervalHours = 0;
            item.IntervalDays = 0;
            item.IntervalDistanceMeters = item.Key == "lube-z" ? 5000 : 10000;
            item.Notes = "Limite inicial sugerido pelo EXPOMIX (heurística, não oficial da Bambu Lab). Ajustável por impressora. Lubrificação calculada somente por percurso.";
            changed = true;
        }
        foreach (var item in Items.Where(i => i.IsAxisLubrication))
        {
            if (item.IntervalHours != 0 || item.IntervalDays != 0) changed = true;
            item.IntervalHours = 0;
            item.IntervalDays = 0;
        }
        if (changed)
        {
            Save();
            StructureChanged?.Invoke();
        }
    }

    public void RecalculateAll()
    {
        _lastEval = DateTime.Now;
        foreach (var item in Items) Recalculate(item);
        Save(); // persiste imediatamente a contagem atualizada após uma nova análise G-code.
        Recalculated?.Invoke();
        RaiseAlerts();
    }

    public void Recalculate(ComponentHealthItem item)
    {
        var printer = _store.Printers.FirstOrDefault(p => p.Id == item.PrinterId);
        item.PrinterName = printer?.Name ?? "—";
        item.IsDemo = printer?.IsDemo ?? false;
        item.CurrentHours = printer?.TotalPrintHours ?? item.LastDoneHours;
        var axisDistance = printer == null ? 0 : GetAxisDistance(printer.Id, item.Key);
        var distanceSinceService = GetDistanceSinceService(item);

        double usedHours = Math.Max(0, item.CurrentHours - item.LastDoneHours);
        double usedDays = Math.Max(0, (DateTime.Now - item.LastDoneAt).TotalDays);

        int cuts = 0;
        if (item.IsCutter && printer != null)
        {
            // Cortes reais: lidos do arquivo de cada trabalho (trocas de filamento da AMS).
            // Sem o arquivo analisado, usa a estimativa "cortes por trabalho".
            var jobs = _store.Jobs.Where(j => j.PrinterId == printer.Id && j.StartedAt >= item.LastDoneAt).ToList();
            int analyzed = 0;
            foreach (var j in jobs)
            {
                var a = _analysis.TryGet(j.JobName, printer.Id);
                if (a != null) { cuts += Math.Max(0, a.Cuts); analyzed++; }
                else cuts += Math.Max(0, item.CutsPerJob);
            }
            if (printer.Status is PrinterStatus.Printing or PrinterStatus.Preparing)
            {
                var cur = _analysis.TryGet(printer.CurrentJobName, printer.Id);
                if (cur != null) cuts += (int)(cur.Cuts * Math.Clamp(printer.ProgressPercent ?? 0, 0, 100) / 100.0);
            }
            item.CutsDetail = jobs.Count == 0 ? "Nenhum trabalho desde a última troca"
                : $"{analyzed} de {jobs.Count} trabalho(s) com arquivo analisado" + (analyzed < jobs.Count ? $"; os demais usam {item.CutsPerJob} corte(s) estimado(s)" : "");
        }
        item.CutsSince = cuts;
        if (item.IsCutter) item.Notes = $"Contagem sincronizada automaticamente: {cuts} corte(s) desde a última manutenção; {DateTime.Now:dd/MM/yyyy HH:mm}.";

        var ratios = new List<double>();
        var parts = new List<string>();
        if (!item.IsAxisLubrication && item.IntervalHours > 0)
        {
            ratios.Add(usedHours / item.IntervalHours);
            parts.Add($"{Math.Max(0, item.IntervalHours - usedHours):0}h de impressão");
        }
        if (!item.IsAxisLubrication && item.IntervalDays > 0)
        {
            ratios.Add(usedDays / item.IntervalDays);
            parts.Add($"{Math.Max(0, item.IntervalDays - usedDays):0} dias");
        }
        if (!item.IsAxisLubrication && item.IntervalCuts > 0)
        {
            ratios.Add(cuts / (double)item.IntervalCuts);
            parts.Add($"~{Math.Max(0, item.IntervalCuts - cuts)} cortes");
        }
        if (item.IsAxisLubrication && item.IntervalDistanceMeters > 0)
        {
            var usedMeters = distanceSinceService / 1000.0;
            ratios.Add(usedMeters / item.IntervalDistanceMeters);
            parts.Add($"{Math.Max(0, item.IntervalDistanceMeters - usedMeters):0.###} m de percurso restantes");
        }

        double worst = ratios.Count > 0 ? ratios.Max() : 0;
        double health = Math.Clamp((1 - worst) * 100, 0, 100);
        item.HealthPercent = Math.Round(health, 2);

        var status = health <= 0 ? MaintenanceDueStatus.Overdue
            : health <= 20 ? MaintenanceDueStatus.DueSoon
            : MaintenanceDueStatus.Ok;

        // Agendamento
        if (item.ScheduledFor.HasValue)
        {
            var d = item.ScheduledFor.Value.Date;
            if (d < DateTime.Today)
            {
                item.ScheduleText = $"Agendada para {d:dd/MM/yyyy} (atrasada)";
                if (!item.IsAxisLubrication && status == MaintenanceDueStatus.Ok) status = MaintenanceDueStatus.DueSoon;
            }
            else if (d == DateTime.Today)
            {
                item.ScheduleText = "Agendada para hoje";
                if (!item.IsAxisLubrication && status == MaintenanceDueStatus.Ok) status = MaintenanceDueStatus.DueSoon;
            }
            else item.ScheduleText = $"Agendada para {d:dd/MM/yyyy}";
        }
        else item.ScheduleText = "Sem agendamento";

        item.Status = status;
        item.StatusLabel = status switch
        {
            MaintenanceDueStatus.Overdue => "Vencido",
            MaintenanceDueStatus.DueSoon => "Atenção",
            _ => "Em dia"
        };
        item.Detail = status == MaintenanceDueStatus.Overdue
            ? "Limite atingido — realizar agora"
            : parts.Count > 0 ? "Restam " + string.Join(" · ", parts) : item.IsAxisLubrication ? "Configure o limite de percurso para este eixo" : "Sem intervalo configurado";
        if (item.IsCutter) item.Detail += $"  ({cuts} cortes)";
        if (item.Key == "lube-x" || item.Key == "lube-y" || item.Key == "lube-z")
            item.Detail += $" · Percurso desde a última lubrificação: {distanceSinceService / 1000:0.###} m (total: {axisDistance / 1000:0.###} m)";
    }

    private void RaiseAlerts()
    {
        foreach (var i in Items.Where(x => x.ScheduledFor.HasValue && x.ScheduledFor.Value.Date <= DateTime.Today))
        {
            var when = i.ScheduledFor!.Value.Date == DateTime.Today ? "hoje" : $"em {i.ScheduledFor:dd/MM/yyyy} (atrasada)";
            _alerts.TryRaiseAlert(i.PrinterId, i.PrinterName, AlertCategory.MaintenanceDue, AlertSeverity.Warning,
                $"Manutenção agendada {when}: {i.Group} — {i.Title}.", _store.Settings.Notifications, i.IsDemo,
                $"sched-{i.Id}-{i.ScheduledFor:yyyyMMdd}");
        }

        foreach (var i in Items.Where(x => x.Status == MaintenanceDueStatus.Overdue))
        {
            _alerts.TryRaiseAlert(i.PrinterId, i.PrinterName, AlertCategory.MaintenanceDue, AlertSeverity.Warning,
                $"{i.Group}: {i.Title} atingiu o limite.", _store.Settings.Notifications, i.IsDemo, $"health-{i.Id}");
        }
    }

    private void CorrectAccidentalAxisXReset()
    {
        var printer = _store.Printers.FirstOrDefault(p => p.Id == "0c8114b75e884c619ddf1c88e384853c" &&
            p.Name.EndsWith(" - 4", StringComparison.Ordinal));
        var item = Items.FirstOrDefault(i => printer != null && i.PrinterId == printer.Id && i.Key == "lube-x" &&
            i.LastDoneAt.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture) == "2026-12-10 13:42:17" &&
            Math.Abs(i.LastDoneDistanceMillimeters - 26474.66) < 0.01);
        if (item == null || item.AxisBaselineCleared) return;
        RestoreAxisService(item);
        App.Accounts?.Audit("Corrigiu o reset acidental do eixo X da A1 4, registrado em 10/12/2026 às 13:42:17.");
    }


    public double GetDistanceSinceService(ComponentHealthItem item)
    {
        // Older versions captured a baseline when initializing all maintenance cards.
        var legacyInitialization = Items.Any(other => other.PrinterId == item.PrinterId &&
            other.Key.StartsWith("clean-", StringComparison.Ordinal) &&
            Math.Abs((other.LastDoneAt - item.LastDoneAt).TotalMilliseconds) < 100);
        var serviced = !item.AxisBaselineCleared && (item.AxisServiceRecorded ||
            (item.LastDoneDistanceMillimeters > 0 && !legacyInitialization));
        var since = serviced ? item.LastDoneAt : (DateTime?)null;
        return GetAxisDistance(item.PrinterId, item.Key, since);
    }

    private double GetAxisDistance(string printerId, string key, DateTime? since = null)
    {
        var c = _axisTravel.Get(printerId, since);
        return key switch { "lube-x" => c.XMillimeters, "lube-y" => c.YMillimeters, "lube-z" => c.ZMillimeters, _ => 0 };
    }

    public void ReloadFromDatabase()
    {
        Items.Clear();
        foreach (var item in _json.Load<List<ComponentHealthItem>>(StoreKey, () => [])) Items.Add(item);
        EnsureDefaults();
        StructureChanged?.Invoke();
        RecalculateAll();
    }

    public void Save()
    {
        if (_started) _json.Save(StoreKey, Items.ToList());
    }

    public void UndoAxisService(ComponentHealthItem item)
    {
        using var change = ChangeJournal.Begin("Desfazer lubrificação");
        if (!item.IsAxisLubrication || item.PreviousAxisService == null) return;
        RestoreAxisService(item);
        App.Accounts?.Audit($"Desfez a lubrificação de {item.Title} ({item.PrinterName}).");
        Recalculated?.Invoke();
    }

    private void RestoreAxisService(ComponentHealthItem item)
    {
        var previous = item.PreviousAxisService;
        item.LastDoneAt = previous?.At ?? default;
        item.LastDoneHours = previous?.Hours ?? 0;
        item.LastDoneDistanceMillimeters = previous?.Distance ?? 0;
        item.AxisServiceRecorded = previous?.Recorded ?? false;
        item.AxisBaselineCleared = previous?.BaselineCleared ?? true;
        item.ScheduledFor = previous?.ScheduledFor;
        item.PreviousAxisService = null;
        item.NotifyAxisServiceChanged();
        Recalculate(item);
        Save();
    }

    public void MarkDone(ComponentHealthItem item)
    {
        using var change = ChangeJournal.Begin("Registrar manutenção");
        if (item.IsAxisLubrication)
        {
            item.PreviousAxisService = new(item.LastDoneAt, item.LastDoneHours,
                item.LastDoneDistanceMillimeters, item.AxisServiceRecorded, item.AxisBaselineCleared, item.ScheduledFor);
            item.AxisServiceRecorded = true;
            item.AxisBaselineCleared = false;
            item.NotifyAxisServiceChanged();
        }
        item.LastDoneAt = DateTime.Now;
        App.Accounts?.Audit($"Registrou {item.Title} como realizada ({item.PrinterName}).");
        item.LastDoneHours = item.CurrentHours;
        item.LastDoneDistanceMillimeters = GetAxisDistance(item.PrinterId, item.Key);
        item.ScheduledFor = null;
        item.ScheduleInput = string.Empty;
        Recalculate(item);
        Save();
        Recalculated?.Invoke();
        _store.NotifyToast($"{item.Title}: realizada e registrada.");
    }

    public void Schedule(ComponentHealthItem item)
    {
        var text = item.ScheduleInput?.Trim();
        DateTime date;
        if (string.IsNullOrWhiteSpace(text))
        {
            // sem data digitada: agenda para o fim do intervalo em dias (ou 7 dias)
            date = DateTime.Today.AddDays(item.IntervalDays > 0 ? item.IntervalDays : 7);
        }
        else if (!DateTime.TryParseExact(text, new[] { "dd/MM/yyyy", "dd/MM/yy", "d/M/yyyy", "dd/MM" },
                     CultureInfo.GetCultureInfo("pt-BR"), DateTimeStyles.None, out date))
        {
            _store.NotifyToast("Data inválida. Use o formato dd/mm/aaaa.", true);
            return;
        }
        if (date.Year < 2000) date = new DateTime(DateTime.Today.Year, date.Month, date.Day);

        item.ScheduledFor = date.Date;
        Recalculate(item);
        Save();
        Recalculated?.Invoke();
        _store.NotifyToast($"{item.Title}: agendada para {date:dd/MM/yyyy}.");
    }

    public void ScheduleOn(ComponentHealthItem item, DateTime date)
    {
        using var change = ChangeJournal.Begin("Agendar manutenção");
        item.ScheduledFor = date.Date;
        item.ScheduleInput = date.ToString("dd/MM/yyyy");
        Recalculate(item);
        Save();
        Recalculated?.Invoke();
        _store.NotifyToast($"{item.Title}: agendada para {date:dd/MM/yyyy}.");
    }

    public void ClearSchedule(ComponentHealthItem item)
    {
        using var change = ChangeJournal.Begin("Remover agendamento");
        item.ScheduledFor = null;
        item.ScheduleInput = string.Empty;
        Recalculate(item);
        Save();
        Recalculated?.Invoke();
    }

    public void ApplyEdit(ComponentHealthItem item)
    {
        using var change = ChangeJournal.Begin("Alterar limites de manutenção");
        item.IsEditing = false;
        Recalculate(item);
        Save();
        Recalculated?.Invoke();
    }
}
