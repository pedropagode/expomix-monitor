using BambuMonitor.Data.Repositories;
using BambuMonitor.Models;
using System.Text.Json;

namespace BambuMonitor.Services;

/// <summary>Registra as transições de impressão e associa o arquivo fatiado ao histórico.</summary>
public sealed class JobRecorderService
{
    private sealed class Watch
    {
        public PrinterStatus? LastStatus;
        public string Job = "—";
        public int Progress;
        public string? FileHint;
        public DateTime? PendingIdleSince;
        public int? Remaining;
        public int Completed;
        public int Failed;
        public DateTime StartedAt = DateTime.Now;
        public double? Grams;
        public string? Material;
        public string? Color;
        public List<FilamentSlotIdentity> Slots = [];
    }

    private readonly AppWorkspaceStore _store;
    private readonly JobHistoryRepository _jobRepo;
    private readonly CostCalculationService _cost;
    private readonly JobAnalysisService _analysis;
    private readonly AxisTravelService _axisTravel;
    private readonly LoggingService _logger;
    private readonly FilamentAccountingService _accounting;
    private readonly PrinterFilamentAssignments _assignments;
    private readonly Dictionary<string, Watch> _watch = [];
    private bool _started;
    private readonly Dictionary<string, DateTime> _archiveAttempts = [];
    private readonly HashSet<string> _recovering = [];

    /// <summary>(impressora, nome do arquivo, resultado)</summary>
    public event Action<PrinterModel, string, JobOutcome>? JobEnded;

    public JobRecorderService(AppWorkspaceStore store, JobHistoryRepository jobRepo, CostCalculationService cost, JobAnalysisService analysis, AxisTravelService axisTravel, LoggingService logger, FilamentAccountingService accounting, PrinterFilamentAssignments assignments)
    {
        _store = store;
        _jobRepo = jobRepo;
        _cost = cost;
        _analysis = analysis;
        _axisTravel = axisTravel;
        _logger = logger;
        _accounting = accounting;
        _assignments = assignments;
        _analysis.Changed += UpdateHistoryWithAnalysis;
    }

    public void UpdateHistoryWithAnalysis()
    {
        foreach (var job in _store.Jobs.Where(j => !j.IsDemo && j.Outcome == JobOutcome.Completed))
        {
            var analysis = _analysis.TryGet(job);
            if (analysis == null) continue;

            bool changed = false;
            var explicitLink = analysis.JobId == job.Id;
            var hadNoTravel = job.AxisXMillimeters.GetValueOrDefault() == 0 &&
                job.AxisYMillimeters.GetValueOrDefault() == 0 && job.AxisZMillimeters.GetValueOrDefault() == 0;
            var analysisHasTravel = analysis.AxisXMillimeters > 0 || analysis.AxisYMillimeters > 0 ||
                analysis.AxisZMillimeters > 0;
            if ((hadNoTravel && analysisHasTravel) || (explicitLink &&
                (job.AxisXMillimeters != analysis.AxisXMillimeters || job.AxisYMillimeters != analysis.AxisYMillimeters ||
                 job.AxisZMillimeters != analysis.AxisZMillimeters)))
            {
                job.AxisXMillimeters = analysis.AxisXMillimeters;
                job.AxisYMillimeters = analysis.AxisYMillimeters;
                job.AxisZMillimeters = analysis.AxisZMillimeters;
                changed = true;
            }
            if (job.FilamentBreakdownJson == null && analysis.FilamentUsage.Count == 0 && analysis.TotalGrams > 0 && job.FilamentSource != "measured" &&
                (job.FilamentSource != "file" || (explicitLink && job.FilamentGrams != analysis.TotalGrams)) &&
                (job.FilamentSource != "estimate" || !analysis.FilamentEstimated || job.FilamentGrams <= 0))
            {
                job.FilamentGrams = analysis.TotalGrams;
                job.FilamentSource = analysis.FilamentEstimated ? "estimate" : "file";
                job.IsConsumptionEstimated = analysis.FilamentEstimated;
                var printer = _store.Printers.FirstOrDefault(p => p.Id == job.PrinterId);
                var (filament, _, _, _) = _cost.CalculateJobCost(job.FilamentGrams, job.DurationMinutes,
                    job.Material, printer, _store.Settings.Costs, FindPrice(job.Material, job.ColorHex));
                job.FilamentCostBrl = filament;
                changed = true;
            }
            if (changed) _jobRepo.Insert(job);
            ApplyFilamentAccounting(job, analysis);
        }
        _axisTravel.Rebuild(_store.Jobs);
    }

    private void ApplyFilamentAccounting(PrintJobRecord job, GcodeAnalysis analysis)
    {
        try { _accounting.Finalize(job, analysis); }
        catch (Microsoft.Data.Sqlite.SqliteException ex)
        {
            _logger.Error("Estoque", $"Contabilização pendente para {job.JobName}; a operação será tentada novamente.", ex);
        }
    }

    public void ConfirmCompleted(PrintJobRecord job)
    {
        if (job.Outcome != JobOutcome.Cancelled) return;
        using var change = ChangeJournal.Begin("Confirmar impressão concluída");
        job.Outcome = JobOutcome.Completed;
        job.Notes = string.Concat(job.Notes, Environment.NewLine, "Conclusão confirmada manualmente no histórico.").Trim();
        _jobRepo.Insert(job);
        UpdateHistoryWithAnalysis();
        var printer = _store.Printers.FirstOrDefault(p => p.Id == job.PrinterId);
        if (printer != null && _analysis.TryGet(job) == null)
            _ = _analysis.TryAutoAnalyzeAsync(printer, job.JobName, jobId: job.Id);
    }

    private double? FindPrice(string material, string color)
    {
        var hex = FilamentProfiles.Hex(color);
        if (hex == null) return null;
        var prices = _store.Filaments.Where(f => !f.IsDemo && double.IsFinite(f.PricePerKg) && f.PricePerKg > 0 &&
            FilamentProfiles.Hex(f.ColorHex) == hex && FilamentProfiles.Compatible(material, f.Material))
            .Select(f => f.PricePerKg).ToList();
        return prices.Count == 0 ? null : prices.Average();
    }

    public void Start()
    {
        if (_started) return;
        _started = true;
        _store.StateTicked += OnTick;
        _store.CollectionsReloaded += UpdateHistoryWithAnalysis;
        _store.Jobs.CollectionChanged += (_, change) =>
        {
            if (change.Action == System.Collections.Specialized.NotifyCollectionChangedAction.Remove)
                _axisTravel.Rebuild(_store.Jobs);
        };
        // Recupera análises já salvas para reconstruir/atualizar o percurso do histórico existente.
        UpdateHistoryWithAnalysis();
        OnTick();
    }

    private static bool IsActive(PrinterStatus s) => s is PrinterStatus.Printing or PrinterStatus.Preparing or PrinterStatus.Paused;

    private void OnTick()
    {
        foreach (var p in _store.Printers.ToList())
        {
            Observe(p);
            if (p.Status != PrinterStatus.Idle || p.LastCommunicationUtc == null || !_recovering.Add(p.Id)) continue;
            var job = _store.Jobs.FirstOrDefault(j => j.PrinterId == p.Id && j.Outcome == JobOutcome.Completed &&
                (j.AxisXMillimeters.GetValueOrDefault() == 0 && j.AxisYMillimeters.GetValueOrDefault() == 0 &&
                 j.AxisZMillimeters.GetValueOrDefault() == 0 || j.FilamentGrams <= 0 ||
                 j.FilamentSlotSnapshotJson != null && j.FilamentBreakdownJson == null && _analysis.TryGetLinked(j.Id) == null) &&
                (!_archiveAttempts.TryGetValue(j.Id, out var last) || DateTime.UtcNow - last > TimeSpan.FromMinutes(30)));
            if (job == null) _recovering.Remove(p.Id);
            else _ = RecoverFromPrinterAsync(p, job);
        }
    }

    private async Task RecoverFromPrinterAsync(PrinterModel printer, PrintJobRecord job)
    {
        _archiveAttempts[job.Id] = DateTime.UtcNow;
        try
        {
            await _analysis.TryAutoAnalyzeAsync(printer, job.JobName, jobId: job.Id);
        }
        finally
        {
            _recovering.Remove(printer.Id);
        }
    }

    private void Observe(PrinterModel p)
    {
        if (!_watch.TryGetValue(p.Id, out var w))
        {
            _watch[p.Id] = w = new Watch { LastStatus = p.Status, Completed = p.TotalCompletedJobs, Failed = p.TotalFailedJobs };
            if (IsActive(p.Status))
            {
                w.StartedAt = DateTime.Now.AddMinutes(-(p.ElapsedMinutes ?? 0));
                Capture(w, p);
            }
            if (!p.PendingFailedJob && !p.PendingCompletedJob) return;
        }

        // FINISH é confirmação explícita de conclusão enviada pela impressora; não inferir cancelamento
        // a partir de progresso/contador que podem chegar atrasados ou não ser enviados.
        if (p.PendingCompletedJob)
        {
            if (w.Job == "—" && !string.IsNullOrWhiteSpace(p.CurrentJobName) && p.CurrentJobName != "—")
                w.Job = p.CurrentJobName;
            if (p.ProgressPercent.HasValue) w.Progress = p.ProgressPercent.Value;
            w.Remaining = p.RemainingMinutes;
            w.Grams = p.EstimatedJobFilamentGrams ?? w.Grams;
            w.Material = p.ActiveMaterial ?? w.Material;
            w.Color = p.ActiveColorHex ?? w.Color;
            if (!string.IsNullOrWhiteSpace(w.Job) && w.Job != "—") Finish(p, w, JobOutcome.Completed);
            p.PendingCompletedJob = false;
            p.CurrentJobName = "—"; p.CurrentJobPreviewPath = string.Empty;
            p.ProgressPercent = null; p.RemainingMinutes = null; p.ElapsedMinutes = null;
            p.CurrentLayer = null; p.TotalLayers = null; p.RefreshFormattedFields();
            w.Job = "—"; w.Progress = 100; w.Remaining = 0; w.Grams = null;
            w.LastStatus = PrinterStatus.Idle;
            return;
        }

        // O estado FAILED é tratado como resultado terminal do trabalho. Registramos o histórico
        // uma única vez e mantemos a impressora Ociosa, sem deixar o badge Falha preso no painel.
        if (p.PendingFailedJob)
        {
            if (w.Job == "—" && !string.IsNullOrWhiteSpace(p.CurrentJobName) && p.CurrentJobName != "—")
                w.Job = p.CurrentJobName;
            if (p.ProgressPercent.HasValue) w.Progress = p.ProgressPercent.Value;
            w.Remaining = p.RemainingMinutes;
            w.Grams = p.EstimatedJobFilamentGrams ?? w.Grams;
            w.Material = p.ActiveMaterial ?? w.Material;
            w.Color = p.ActiveColorHex ?? w.Color;

            bool hasJob = (w.LastStatus is { } previous && IsActive(previous))
                || (!string.IsNullOrWhiteSpace(w.Job) && w.Job != "—");
            if (hasJob)
                Finish(p, w, JobOutcome.Failed);

            p.PendingFailedJob = false;
            p.Status = PrinterStatus.Idle;
            p.StatusLabel = "Ociosa";
            p.CurrentJobName = "—";
            p.CurrentJobPreviewPath = string.Empty;
            p.ProgressPercent = null;
            p.RemainingMinutes = null;
            p.ElapsedMinutes = null;
            p.CurrentLayer = null;
            p.TotalLayers = null;
            p.RefreshFormattedFields();
            w.Job = "—"; w.Progress = 0; w.Remaining = null; w.Grams = null;
            w.LastStatus = PrinterStatus.Idle;
            return;
        }

        var cur = p.Status;
        if (IsActive(cur))
        {
            if (w.PendingIdleSince.HasValue &&
                !string.IsNullOrWhiteSpace(p.CurrentJobName) &&
                JobAnalysisService.Normalize(p.CurrentJobName) != JobAnalysisService.Normalize(w.Job))
            {
                Finish(p, w, JobOutcome.Cancelled);
                w.LastStatus = PrinterStatus.Idle;
            }
            w.PendingIdleSince = null;
            bool starting = w.LastStatus is not { } before || !IsActive(before);
            if (starting)
            {
                w.FileHint = null;
                w.Slots = [];
                w.Completed = p.TotalCompletedJobs;
                w.Failed = p.TotalFailedJobs;
                w.StartedAt = DateTime.Now.AddMinutes(-(p.ElapsedMinutes ?? 0));
            }
            Capture(w, p);
        }
        else if (w.LastStatus is { } prev && IsActive(prev) && cur is PrinterStatus.Idle or PrinterStatus.Fault)
        {
            var outcome = cur == PrinterStatus.Fault || p.TotalFailedJobs > w.Failed ? JobOutcome.Failed
                : (p.TotalCompletedJobs > w.Completed) ? JobOutcome.Completed
                : JobOutcome.Cancelled;

            if (outcome == JobOutcome.Cancelled)
            {
                w.PendingIdleSince ??= DateTime.UtcNow;
                if (DateTime.UtcNow - w.PendingIdleSince < TimeSpan.FromSeconds(30)) return;
            }
            w.PendingIdleSince = null;
            Finish(p, w, outcome);
            if (cur == PrinterStatus.Fault)
            {
                p.Status = PrinterStatus.Idle;
                p.StatusLabel = "Ociosa";
                p.CurrentJobName = "—";
                p.CurrentJobPreviewPath = string.Empty;
                p.ProgressPercent = null;
                p.RemainingMinutes = null;
                p.ElapsedMinutes = null;
                p.RefreshFormattedFields();
            }
            w.Job = "—"; w.Progress = 0; w.Remaining = null; w.Grams = null;
        }

        if (cur is PrinterStatus.Idle or PrinterStatus.Fault || IsActive(cur)) w.LastStatus = p.Status;
    }

    private void Capture(Watch w, PrinterModel p)
    {
        var slots = _assignments.Snapshot(p);
        if (slots.Count > 0) w.Slots = slots;
        if (!string.IsNullOrWhiteSpace(p.CurrentJobName) && p.CurrentJobName != "—") w.Job = p.CurrentJobName;
        if (p.ProgressPercent.HasValue) w.Progress = p.ProgressPercent.Value;
        if (!string.IsNullOrWhiteSpace(p.CurrentGcodeFileName)) w.FileHint = p.CurrentGcodeFileName;
        w.Remaining = p.RemainingMinutes;
        w.Grams = p.EstimatedJobFilamentGrams ?? w.Grams;
        w.Material = p.ActiveMaterial ?? w.Material;
        w.Color = p.ActiveColorHex ?? w.Color;

        // Tenta capturar durante toda a impressão: gcode_file/3MF pode aparecer alguns segundos
        // depois do primeiro pacote RUNNING. O serviço limita novas tentativas por arquivo a 4 min.
        if (!p.IsDemo && w.Job != "—")
            _ = _analysis.TryAutoAnalyzeAsync(p, w.Job, p.CurrentGcodeFileName, jobId: PrintIdentity(p.Id, w.Job, w.StartedAt));
    }

    private static string PrintIdentity(string printerId, string name, DateTime start)
    {
        var identity = $"{printerId}|{name}|{start:O}";
        return Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(identity)));
    }

    private void Finish(PrinterModel p, Watch w, JobOutcome outcome)
    {
        var jobName = w.Job;
        var minutes = Math.Max(1, (int)Math.Round((DateTime.Now - w.StartedAt).TotalMinutes));

        if (!p.IsDemo)
        {
            var id = PrintIdentity(p.Id, jobName, w.StartedAt);
            var analysis = _analysis.TryGetForPrint(id, jobName, p.Id);
            double fullGrams = analysis?.TotalGrams > 0 ? analysis.TotalGrams : (w.Grams ?? 0);
            double grams = outcome == JobOutcome.Completed ? fullGrams : fullGrams * Math.Clamp(w.Progress, 0, 100) / 100.0;
            var material = w.Material ?? p.DefaultMaterial;
            if (string.IsNullOrWhiteSpace(jobName) || JobAnalysisService.Normalize(jobName) is "—" or "-") return;
            var fromFile = outcome == JobOutcome.Completed && analysis is { TotalGrams: > 0, FilamentEstimated: false };
            var color = w.Color ?? "#22C55E";
            var (fc, ec, oc, est) = _cost.CalculateJobCost(grams, minutes, material, p, _store.Settings.Costs,
                FindPrice(material, color), isConsumptionEstimated: !fromFile);
            if (_store.Jobs.Any(j => j.Id == id)) return;

            var record = new PrintJobRecord
            {
                Id = id, PrinterId = p.Id,
                PrinterName = p.Name,
                JobName = jobName,
                Material = material,
                ColorHex = w.Color ?? "#22C55E",
                StartedAt = w.StartedAt,
                EndedAt = DateTime.Now,
                DurationMinutes = minutes,
                FilamentGrams = grams,
                FilamentSlotSnapshotJson = JsonSerializer.Serialize(w.Slots),
                FilamentSource = fromFile ? "file" : grams > 0 ? "estimate" : string.Empty,
                AxisXMillimeters = outcome == JobOutcome.Completed ? analysis?.AxisXMillimeters : null,
                AxisYMillimeters = outcome == JobOutcome.Completed ? analysis?.AxisYMillimeters : null,
                AxisZMillimeters = outcome == JobOutcome.Completed ? analysis?.AxisZMillimeters : null,
                IsConsumptionEstimated = est,
                FilamentCostBrl = fc,
                EnergyCostBrl = ec,
                OperationalCostBrl = oc,
                Outcome = outcome,
                Notes = analysis != null ? $"Arquivo analisado: {analysis.Summary}" : string.Empty
            };
            _jobRepo.Insert(record);
            if (outcome == JobOutcome.Completed && analysis != null) ApplyFilamentAccounting(record, analysis);
            _logger.Info("History", $"Impressão registrada: {jobName} ({p.Name}) — {record.OutcomeLabel}, duração {record.DurationDisplay}.");

            if (outcome == JobOutcome.Completed) p.TotalCompletedJobs++;
            else if (outcome == JobOutcome.Failed) p.TotalFailedJobs++;
            p.TotalPrintHours = Math.Round(p.TotalPrintHours + minutes / 60.0, 2);

            _store.Jobs.Insert(0, record);
            if (outcome == JobOutcome.Completed && _analysis.TryGetLinked(id) == null)
                _ = _analysis.TryAutoAnalyzeAsync(p, jobName, w.FileHint, jobId: id);
            if (outcome == JobOutcome.Completed) _axisTravel.Rebuild(_store.Jobs);

            switch (outcome)
            {
                case JobOutcome.Completed:
                    _store.RaiseAlert(p, AlertCategory.JobCompleted, AlertSeverity.Info, $"Trabalho concluído: {jobName}", $"job-done-{p.Id}-{DateTime.Now:yyyyMMddHHmm}");
                    break;
                case JobOutcome.Failed:
                    // mesma chave do alerta de falha reportada pela impressora (evita notificação duplicada)
                    _store.RaiseAlert(p, AlertCategory.PrintFailed, AlertSeverity.Critical, $"Falha na impressão: {jobName}", $"fault-{p.Id}-{w.StartedAt:yyyyMMddHHmmss}");
                    break;
            }
        }

        JobEnded?.Invoke(p, jobName, outcome);
    }
}
