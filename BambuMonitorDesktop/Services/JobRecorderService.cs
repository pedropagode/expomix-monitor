using System.Windows;
using BambuMonitor.Data.Repositories;
using BambuMonitor.Models;
using Application = System.Windows.Application;

namespace BambuMonitor.Services;

/// <summary>
/// Observa as transições de estado das impressoras e registra cada impressão REAL no histórico
/// (concluída, falha ou interrompida), gera o alerta correspondente e dispara a leitura do arquivo
/// (trocas de filamento/cortes). Impressões de demonstração já são registradas pelo simulador.
/// </summary>
public sealed class JobRecorderService
{
    private sealed class Watch
    {
        public PrinterStatus? LastStatus;
        public string Job = "—";
        public int Progress;
        public int? Remaining;
        public int Completed;
        public int Failed;
        public DateTime StartedAt = DateTime.Now;
        public double? Grams;
        public string? Material;
        public string? Color;
    }

    private readonly AppWorkspaceStore _store;
    private readonly JobHistoryRepository _jobRepo;
    private readonly CostCalculationService _cost;
    private readonly JobAnalysisService _analysis;
    private readonly AxisTravelService _axisTravel;
    private readonly Dictionary<string, Watch> _watch = [];
    private bool _started;

    /// <summary>(impressora, nome do arquivo, resultado)</summary>
    public event Action<PrinterModel, string, JobOutcome>? JobEnded;

    public JobRecorderService(AppWorkspaceStore store, JobHistoryRepository jobRepo, CostCalculationService cost, JobAnalysisService analysis, AxisTravelService axisTravel)
    {
        _store = store;
        _jobRepo = jobRepo;
        _cost = cost;
        _analysis = analysis;
        _axisTravel = axisTravel;
    }

    public void Start()
    {
        if (_started) return;
        _started = true;
        _store.StateTicked += OnTick;
        OnTick();
    }

    private static bool IsActive(PrinterStatus s) => s is PrinterStatus.Printing or PrinterStatus.Preparing or PrinterStatus.Paused;

    private void OnTick()
    {
        foreach (var p in _store.Printers.ToList()) Observe(p);
    }

    private void Observe(PrinterModel p)
    {
        if (!_watch.TryGetValue(p.Id, out var w))
        {
            _watch[p.Id] = w = new Watch { LastStatus = p.Status, Completed = p.TotalCompletedJobs, Failed = p.TotalFailedJobs };
            if (IsActive(p.Status)) Capture(w, p, newJob: true);
            if (!p.PendingFailedJob) return;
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
            bool starting = w.LastStatus is not { } before || !IsActive(before);
            if (starting)
            {
                w.Completed = p.TotalCompletedJobs;
                w.Failed = p.TotalFailedJobs;
                w.StartedAt = DateTime.Now.AddMinutes(-(p.ElapsedMinutes ?? 0));
            }
            Capture(w, p, starting);
        }
        else if (w.LastStatus is { } prev && IsActive(prev) && cur is PrinterStatus.Idle or PrinterStatus.Fault)
        {
            var outcome = cur == PrinterStatus.Fault || p.TotalFailedJobs > w.Failed ? JobOutcome.Failed
                : (w.Progress >= 98 || w.Remaining == 0 || p.TotalCompletedJobs > w.Completed) ? JobOutcome.Completed
                : JobOutcome.Cancelled;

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

    private void Capture(Watch w, PrinterModel p, bool newJob)
    {
        if (!string.IsNullOrWhiteSpace(p.CurrentJobName) && p.CurrentJobName != "—") w.Job = p.CurrentJobName;
        if (p.ProgressPercent.HasValue) w.Progress = p.ProgressPercent.Value;
        w.Remaining = p.RemainingMinutes;
        w.Grams = p.EstimatedJobFilamentGrams ?? w.Grams;
        w.Material = p.ActiveMaterial ?? w.Material;
        w.Color = p.ActiveColorHex ?? w.Color;

        // começou uma impressão real: lê o arquivo (na impressora) para contar trocas/cortes
        if (newJob && !p.IsDemo && w.Job != "—")
            _ = _analysis.TryAutoAnalyzeAsync(p, w.Job);
    }

    private async Task AddTravelWhenAnalysisReadyAsync(PrinterModel printer, string jobName, double fraction, string token)
    {
        try
        {
            // A captura FTPS pode terminar depois do trabalho curto; aguarda sem bloquear a thread da interface.
            for (int i = 0; i < 36; i++)
            {
                var analysis = _analysis.TryGet(jobName, printer.Id);
                if (analysis != null) { _axisTravel.AddJob(printer, analysis, fraction, token); return; }
                await Task.Delay(TimeSpan.FromSeconds(5));
            }
        }
        catch (Exception ex)
        {
            System.Diagnostics.Debug.WriteLine($"Falha ao concluir cálculo de percurso: {ex.Message}");
        }
    }

    private void Finish(PrinterModel p, Watch w, JobOutcome outcome)
    {
        var jobName = w.Job;
        var minutes = Math.Max(1, (int)Math.Round((DateTime.Now - w.StartedAt).TotalMinutes));

        if (!p.IsDemo)
        {
            var analysis = _analysis.TryGet(jobName, p.Id);
            var travelFraction = outcome == JobOutcome.Completed ? 1.0 : Math.Clamp(w.Progress, 0, 100) / 100.0;
            var travelToken = $"{jobName}|{w.StartedAt:O}";
            if (analysis != null)
                _axisTravel.AddJob(p, analysis, travelFraction, travelToken);
            else if (travelFraction > 0 && !string.IsNullOrWhiteSpace(p.IpAddress) && !string.IsNullOrWhiteSpace(p.EncryptedAccessCode))
                _ = AddTravelWhenAnalysisReadyAsync(p, jobName, travelFraction, travelToken);
            double fullGrams = w.Grams ?? analysis?.TotalGrams ?? 0;
            double grams = outcome == JobOutcome.Completed ? fullGrams : fullGrams * Math.Clamp(w.Progress, 0, 100) / 100.0;
            var material = w.Material ?? p.DefaultMaterial;
            var (fc, ec, oc, est) = _cost.CalculateJobCost(grams, minutes, material, p, _store.Settings.Costs);

            var record = new PrintJobRecord
            {
                PrinterId = p.Id,
                PrinterName = p.Name,
                JobName = jobName,
                Material = material,
                ColorHex = w.Color ?? "#22C55E",
                StartedAt = w.StartedAt,
                EndedAt = DateTime.Now,
                DurationMinutes = minutes,
                FilamentGrams = Math.Round(grams, 1),
                IsConsumptionEstimated = est,
                FilamentCostBrl = fc,
                EnergyCostBrl = ec,
                OperationalCostBrl = oc,
                Outcome = outcome,
                Notes = analysis != null ? $"Arquivo analisado: {analysis.Summary}" : string.Empty
            };
            _jobRepo.Insert(record);

            if (outcome == JobOutcome.Completed) p.TotalCompletedJobs++;
            else if (outcome == JobOutcome.Failed) p.TotalFailedJobs++;
            p.TotalPrintHours = Math.Round(p.TotalPrintHours + minutes / 60.0, 2);

            Application.Current?.Dispatcher.Invoke(() => _store.Jobs.Insert(0, record));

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
