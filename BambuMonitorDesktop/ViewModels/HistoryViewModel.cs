using System.Collections.ObjectModel;
using System.Globalization;
using System.Diagnostics;
using System.IO;
using System.Windows;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using BambuMonitor.Models;
using BambuMonitor.Services;
using SaveFileDialog = Microsoft.Win32.SaveFileDialog;

namespace BambuMonitor.ViewModels;

public partial class HistoryViewModel : ObservableObject
{
    private readonly AppWorkspaceStore _store;
    private readonly ExportService _exportService;
    private readonly JobAnalysisService _analysis;

    [ObservableProperty] private string selectedPrinter = "Todas";
    [ObservableProperty] private string selectedMaterial = "Todos";
    [ObservableProperty] private string selectedOutcome = "Todos";
    [ObservableProperty] private DateTime? dateFrom = DateTime.Today.AddDays(-30);
    [ObservableProperty] private DateTime? dateTo = DateTime.Today;
    [ObservableProperty] private string searchText = string.Empty;

    [ObservableProperty] private int totalJobsCount;
    [ObservableProperty] private int completedJobsCount;
    [ObservableProperty] private int failedJobsCount;
    [ObservableProperty] private double totalHoursSum;
    [ObservableProperty] private double totalGramsSum;
    [ObservableProperty] private double totalCostSum;

    // Production Calendar
    [ObservableProperty] private DateTime calendarMonth = new(DateTime.Today.Year, DateTime.Today.Month, 1);
    [ObservableProperty] private string calendarMonthTitle = string.Empty;
    [ObservableProperty] private string selectedDayDetail = "Clique em um dia do calendário para ver detalhes.";

    // Visão de um dia específico
    [ObservableProperty] private bool isDayView;
    [ObservableProperty] private DateTime dayDate = DateTime.Today;
    [ObservableProperty] private string dayTitle = string.Empty;
    [ObservableProperty] private string daySummary = string.Empty;
    public ObservableCollection<DayJobItem> DayJobs { get; } = [];

    public ObservableCollection<PrintJobRecord> FilteredJobs { get; } = [];
    public ObservableCollection<ProductionCalendarDay> CalendarDays { get; } = [];
    public ObservableCollection<string> PrinterFilterOptions { get; } = ["Todas"];

    public string[] MaterialFilterOptions { get; } = ["Todos", "PLA", "PETG", "ABS", "TPU", "ASA", "PA"];
    public string[] OutcomeFilterOptions { get; } = ["Todos", "Concluído", "Cancelado", "Falha"];

    public HistoryViewModel(AppWorkspaceStore store, ExportService exportService, JobAnalysisService analysis)
    {
        _analysis = analysis;
        _store = store;
        _exportService = exportService;
        _store.CollectionsReloaded += Refresh;
    }

    partial void OnSelectedPrinterChanged(string value) => ApplyFilters();
    partial void OnSelectedMaterialChanged(string value) => ApplyFilters();
    partial void OnSelectedOutcomeChanged(string value) => ApplyFilters();
    partial void OnDateFromChanged(DateTime? value) => ApplyFilters();
    partial void OnDateToChanged(DateTime? value) => ApplyFilters();
    partial void OnSearchTextChanged(string value) => ApplyFilters();
    partial void OnCalendarMonthChanged(DateTime value) => BuildCalendar();

    public void Refresh()
    {
        var names = _store.Printers.Select(p => p.Name).Distinct().OrderBy(n => n).ToList();
        PrinterFilterOptions.Clear();
        PrinterFilterOptions.Add("Todas");
        foreach (var n in names) PrinterFilterOptions.Add(n);
        if (!PrinterFilterOptions.Contains(SelectedPrinter)) SelectedPrinter = "Todas";

        ApplyFilters();
        BuildCalendar();
    }

    [RelayCommand]
    private void ApplyFilters()
    {
        FilteredJobs.Clear();
        var items = _store.Jobs.Where(j =>
        {
            if (SelectedPrinter != "Todas" && !j.PrinterName.Equals(SelectedPrinter, StringComparison.OrdinalIgnoreCase))
                return false;
            if (SelectedMaterial != "Todos" && !j.Material.Equals(SelectedMaterial, StringComparison.OrdinalIgnoreCase))
                return false;
            if (SelectedOutcome != "Todos" && !j.OutcomeLabel.Equals(SelectedOutcome, StringComparison.OrdinalIgnoreCase))
                return false;
            if (DateFrom.HasValue && j.StartedAt.Date < DateFrom.Value.Date)
                return false;
            if (DateTo.HasValue && j.StartedAt.Date > DateTo.Value.Date)
                return false;
            if (!string.IsNullOrWhiteSpace(SearchText) &&
                !j.JobName.Contains(SearchText, StringComparison.OrdinalIgnoreCase) &&
                !j.PrinterName.Contains(SearchText, StringComparison.OrdinalIgnoreCase))
                return false;
            return true;
        }).ToList();

        foreach (var j in items) FilteredJobs.Add(j);

        TotalJobsCount = items.Count;
        CompletedJobsCount = items.Count(x => x.Outcome == JobOutcome.Completed);
        FailedJobsCount = items.Count(x => x.Outcome == JobOutcome.Failed);
        TotalHoursSum = Math.Round(items.Sum(x => x.DurationMinutes) / 60.0, 1);
        TotalGramsSum = Math.Round(items.Sum(x => x.FilamentGrams), 1);
        TotalCostSum = Math.Round(items.Sum(x => x.TotalCostBrl), 2);
    }

    [RelayCommand]
    private void PreviousMonth() => CalendarMonth = CalendarMonth.AddMonths(-1);

    [RelayCommand]
    private void NextMonth() => CalendarMonth = CalendarMonth.AddMonths(1);

    [RelayCommand]
    private void SelectCalendarDay(ProductionCalendarDay? day)
    {
        if (day == null) return;
        SelectedDayDetail = day.TooltipSummary;
        OpenDay(day.Date);
    }

    /// <summary>Abre o dia no histórico; impressões da impressora indicada (ex.: vindas de uma notificação) ficam em destaque.</summary>
    public void OpenDay(DateTime date, string? highlightPrinterId = null)
    {
        DayDate = date.Date;
        var pt = CultureInfo.GetCultureInfo("pt-BR");
        DayTitle = pt.TextInfo.ToTitleCase(DayDate.ToString("dddd, dd 'de' MMMM 'de' yyyy", pt));

        var jobs = _store.Jobs.Where(j => j.StartedAt.Date == DayDate || (j.EndedAt.HasValue && j.EndedAt.Value.Date == DayDate)).ToList();
        var items = jobs.Select(j => new DayJobItem(j, _analysis.TryGet(j.JobName, j.PrinterId))
        {
            IsHighlighted = highlightPrinterId != null && j.PrinterId == highlightPrinterId
        }).ToList();

        DayJobs.Clear();
        foreach (var i in items.OrderByDescending(x => x.IsHighlighted).ThenByDescending(x => x.Job.StartedAt))
        {
            i.IsExpanded = i.IsHighlighted;
            DayJobs.Add(i);
        }

        int ok = jobs.Count(j => j.Outcome == JobOutcome.Completed);
        int bad = jobs.Count(j => j.Outcome is JobOutcome.Failed or JobOutcome.Cancelled);
        DaySummary = jobs.Count == 0
            ? "Nenhuma impressão registrada neste dia."
            : $"{jobs.Count} impressão(ões) · {ok} concluída(s) · {bad} com falha/cancelada(s) · {jobs.Sum(j => j.DurationMinutes) / 60.0:0.0}h · {jobs.Sum(j => j.FilamentGrams):0}g · R$ {jobs.Sum(j => j.TotalCostBrl):0.00}";

        IsDayView = true;
    }

    [RelayCommand] private void CloseDay() => IsDayView = false;
    [RelayCommand] private void PrevDay() => OpenDay(DayDate.AddDays(-1));
    [RelayCommand] private void NextDay() => OpenDay(DayDate.AddDays(1));
    [RelayCommand] private void Today() => OpenDay(DateTime.Today);
    [RelayCommand] private void OpenJobDay(PrintJobRecord? job) { if (job != null) OpenDay(job.StartedAt.Date, job.PrinterId); }
    [RelayCommand] private void ToggleJob(DayJobItem? item) { if (item != null) item.IsExpanded = !item.IsExpanded; }

    private void BuildCalendar()
    {
        var pt = CultureInfo.GetCultureInfo("pt-BR");
        CalendarMonthTitle = pt.TextInfo.ToTitleCase(CalendarMonth.ToString("MMMM yyyy", pt));
        CalendarDays.Clear();

        var firstOfMonth = new DateTime(CalendarMonth.Year, CalendarMonth.Month, 1);
        int offset = (int)firstOfMonth.DayOfWeek; // Sunday = 0
        var gridStart = firstOfMonth.AddDays(-offset);
        var pal = _store.Settings.Palette;

        for (int i = 0; i < 42; i++)
        {
            var date = gridStart.AddDays(i);
            var dayJobs = _store.Jobs.Where(j => j.StartedAt.Date == date.Date).ToList();
            var hours = Math.Round(dayJobs.Sum(j => j.DurationMinutes) / 60.0, 1);

            string colorHex = dayJobs.Count switch
            {
                0 => pal.SurfaceElevated,
                1 => "#14532D",
                2 => "#15803D",
                _ => pal.Primary
            };

            CalendarDays.Add(new ProductionCalendarDay
            {
                Date = date,
                IsCurrentMonth = date.Month == CalendarMonth.Month,
                JobsCount = dayJobs.Count,
                CompletedCount = dayJobs.Count(x => x.Outcome == JobOutcome.Completed),
                TotalHours = hours,
                TotalGrams = Math.Round(dayJobs.Sum(x => x.FilamentGrams), 1),
                TotalCostBrl = Math.Round(dayJobs.Sum(x => x.TotalCostBrl), 2),
                IntensityColorHex = colorHex
            });
        }
    }

    [RelayCommand]
    private void ExportCsv()
    {
        var dlg = new SaveFileDialog
        {
            Filter = "CSV (*.csv)|*.csv",
            FileName = $"bambumonitor-historico-{DateTime.Now:yyyyMMdd-HHmm}.csv"
        };
        if (dlg.ShowDialog() == true)
        {
            _exportService.ExportJobsCsv(dlg.FileName, FilteredJobs);
            _store.NotifyToast("Relatório CSV exportado com sucesso.");
        }
    }

    [RelayCommand]
    private void ExportExcel()
    {
        var dlg = new SaveFileDialog
        {
            Filter = "Excel (*.xlsx)|*.xlsx",
            FileName = $"bambumonitor-historico-{DateTime.Now:yyyyMMdd-HHmm}.xlsx"
        };
        if (dlg.ShowDialog() == true)
        {
            _exportService.ExportJobsExcel(dlg.FileName, FilteredJobs);
            _store.NotifyToast("Planilha Excel (.xlsx) exportada com sucesso.");
        }
    }

    [RelayCommand]
    private void ExportPdf()
    {
        var dlg = new SaveFileDialog
        {
            Filter = "PDF (*.pdf)|*.pdf",
            FileName = $"bambumonitor-historico-{DateTime.Now:yyyyMMdd-HHmm}.pdf"
        };
        if (dlg.ShowDialog() == true)
        {
            _exportService.ExportJobsPdf(dlg.FileName, FilteredJobs);
            _store.NotifyToast("Relatório PDF exportado com sucesso.");
        }
    }
}


/// <summary>Linha do "dia aberto" no histórico: cartão expansível com detalhes de uma impressão.</summary>
public partial class DayJobItem : ObservableObject
{
    public PrintJobRecord Job { get; }
    public GcodeAnalysis? Analysis { get; }

    [ObservableProperty] private bool isHighlighted;
    [ObservableProperty] private bool isExpanded;

    public DayJobItem(PrintJobRecord job, GcodeAnalysis? analysis)
    {
        Job = job;
        Analysis = analysis;
    }

    public string TimeRange => Job.EndedAt.HasValue
        ? $"{Job.StartedAt:HH:mm} → {Job.EndedAt:HH:mm}"
        : $"{Job.StartedAt:HH:mm} → em andamento";
    public string SubTitle => $"{Job.PrinterName} · {TimeRange} · {Job.DurationDisplay}";
    public string OutcomeKey => Job.Outcome switch
    {
        JobOutcome.Completed => "StatusOnline",
        JobOutcome.Failed => "StatusError",
        JobOutcome.Cancelled => "StatusPaused",
        _ => "StatusIdle"
    };
    public string FilamentText => $"{Job.FilamentGrams:0.0} g ({Job.MeasurementSourceLabel.ToLowerInvariant()})";
    public string CostText => $"Filamento R$ {Job.FilamentCostBrl:0.00} · Energia R$ {Job.EnergyCostBrl:0.00} · Operacional R$ {Job.OperationalCostBrl:0.00} = R$ {Job.TotalCostBrl:0.00}";
    public string AnalysisText => Analysis != null
        ? $"{Analysis.Summary} (fonte: {Analysis.Source})"
        : "Arquivo ainda não analisado — importe o .3mf em Manutenção para contar trocas e cortes.";
    public string NotesText => string.IsNullOrWhiteSpace(Job.Notes) ? "—" : Job.Notes;

    [RelayCommand]
    private void OpenInBambuStudio()
    {
        var path = Analysis?.LocalFilePath;
        if (string.IsNullOrWhiteSpace(path) || !File.Exists(path))
        {
            System.Windows.MessageBox.Show("O arquivo 3MF não está disponível localmente. Faça uma nova impressão com a captura FTPS ativa ou importe o arquivo em Manutenção.", "Arquivo indisponível", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }
        try { Process.Start(new ProcessStartInfo(path) { UseShellExecute = true }); }
        catch (Exception ex) { System.Windows.MessageBox.Show($"Não foi possível abrir o arquivo: {ex.Message}", "Bambu Studio", MessageBoxButton.OK, MessageBoxImage.Warning); }
    }
}
