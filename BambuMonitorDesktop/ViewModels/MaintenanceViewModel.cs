using System.Collections.ObjectModel;
using System.Windows;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using BambuMonitor.Models;
using BambuMonitor.Services;
using MessageBox = System.Windows.MessageBox;

namespace BambuMonitor.ViewModels;

public partial class MaintenanceViewModel : ObservableObject
{
    private readonly AppWorkspaceStore _store;
    private readonly ComponentHealthService _health;
    private readonly JobAnalysisService _analysisService;
    private readonly AxisTravelService _axisTravel;
    private readonly JobRecorderService _recorder;

    [ObservableProperty] private string selectedFilter = "Todas";
    [ObservableProperty] private string? editingId;
    [ObservableProperty] private string formPrinterId = string.Empty;
    [ObservableProperty] private string formTitle = "Limpeza da mesa";
    [ObservableProperty] private string formCategory = "Limpeza da mesa";
    [ObservableProperty] private int formIntervalDays = 14;
    [ObservableProperty] private int formIntervalHours = 50;
    [ObservableProperty] private string formNotes = string.Empty;

    [ObservableProperty] private int overdueCount;
    [ObservableProperty] private int dueSoonCount;
    [ObservableProperty] private int okCount;

    [ObservableProperty] private PrinterModel? selectedHealthPrinter;
    [ObservableProperty] private bool hasHealthItems;
    [ObservableProperty] private int healthAttentionCount;
    [ObservableProperty] private string axisTravelSummary = "Aguardando análise dos arquivos G-code das impressões.";

    public ObservableCollection<ComponentGroup> HealthGroups { get; } = [];
    public ObservableCollection<ComponentHealthItem> UpcomingSchedules { get; } = [];
    public ObservableCollection<GcodeAnalysis> Analyses => _analysisService.Analyses;
    [ObservableProperty] private bool hasUpcoming;
    [ObservableProperty] private string pendingAnalysisText = string.Empty;
    public ObservableCollection<MaintenanceTask> FilteredTasks { get; } = [];
    public ObservableCollection<PrinterModel> Printers => _store.Printers;

    public string[] FilterOptions { get; } = ["Todas", "Vencidas", "Próximas", "Em dia"];
    public string[] CategoryOptions { get; } =
    [
        "Limpeza da mesa",
        "Limpeza do bico",
        "Verificação de correias",
        "Inspeção de ventiladores",
        "Verificação do extrusor",
        "Limpeza de componentes",
        "Inspeção de desgaste"
    ];

    public MaintenanceViewModel(AppWorkspaceStore store, ComponentHealthService health, JobAnalysisService analysisService, AxisTravelService axisTravel, JobRecorderService recorder)
    {
        _analysisService = analysisService;
        _axisTravel = axisTravel;
        _recorder = recorder;
        _store = store;
        _health = health;
        _store.CollectionsReloaded += Refresh;
        _health.StructureChanged += RebuildHealthGroups;
        _health.Recalculated += () =>
        {
            HealthAttentionCount = _health.Items.Count(i => i.Status != MaintenanceDueStatus.Ok);
            RebuildUpcoming();
            UpdateAxisTravelSummary();
        };
        _analysisService.Changed += UpdatePendingAnalysis;
        _axisTravel.Changed += UpdateAxisTravelSummary;
        if (App.Accounts is { } accounts)
            accounts.Changed += () =>
            {
                if (!accounts.IsAdmin)
                    foreach (var item in _health.Items) item.IsEditing = false;
            };
    }

    partial void OnSelectedHealthPrinterChanged(PrinterModel? value) { RebuildHealthGroups(); UpdateAxisTravelSummary(); }


    private void UpdateAxisTravelSummary()
    {
        var printer = SelectedHealthPrinter ?? _store.Printers.FirstOrDefault();
        if (printer == null) { AxisTravelSummary = "Cadastre uma impressora para iniciar o acompanhamento dos eixos."; return; }
        var c = _axisTravel.Get(printer.Id);
        string Since(string key)
        {
            var item = _health.Items.FirstOrDefault(i => i.PrinterId == printer.Id && i.Key == key);
            return ((item == null ? 0 : _health.GetDistanceSinceService(item)) / 1000).ToString("0.###");
        }
        var completedJobs = _store.Jobs.Count(j => j.PrinterId == printer.Id && !j.IsDemo && j.Outcome == JobOutcome.Completed);
        var missingGcode = Math.Max(0, completedJobs - c.AnalyzedJobs);
        AxisTravelSummary = $"{printer.Name} · Total somado do histórico: X {c.XMillimeters/1000:0.###} m | Y {c.YMillimeters/1000:0.###} m | Z {c.ZMillimeters/1000:0.###} m. " +
            $"Desde a última lubrificação: X {Since("lube-x")} m | Y {Since("lube-y")} m | Z {Since("lube-z")} m. " +
            $"G-code associado: {c.AnalyzedJobs}/{completedJobs} impressões concluídas; {missingGcode} sem arquivo compatível no histórico.";
    }

    private void RebuildHealthGroups()
    {
        HealthGroups.Clear();
        var printer = SelectedHealthPrinter ?? _store.Printers.FirstOrDefault();
        if (printer == null) { HasHealthItems = false; return; }

        foreach (var g in _health.Items.Where(i => i.PrinterId == printer.Id).GroupBy(i => i.Group))
        {
            var grp = new ComponentGroup { Name = g.Key };
            foreach (var i in g) grp.Items.Add(i);
            HealthGroups.Add(grp);
        }
        HasHealthItems = HealthGroups.Count > 0;
        HealthAttentionCount = _health.Items.Count(i => i.Status != MaintenanceDueStatus.Ok);
    }

    private void RebuildUpcoming()
    {
        UpcomingSchedules.Clear();
        foreach (var i in _health.Items.Where(x => x.ScheduledFor.HasValue).OrderBy(x => x.ScheduledFor).Take(12))
            UpcomingSchedules.Add(i);
        HasUpcoming = UpcomingSchedules.Count > 0;
    }

    private void UpdatePendingAnalysis()
    {
        int pending = _store.Jobs.Count(j => !j.IsDemo && j.Outcome == JobOutcome.Completed &&
            !j.AxisXMillimeters.HasValue && _analysisService.TryGet(j) == null);
        PendingAnalysisText = pending == 0 ? "Todos os arquivos dos trabalhos registrados já foram analisados."
            : $"{pending} arquivo(s) de trabalhos registrados ainda não foram analisados — importe o .3mf abaixo (a leitura automática pela rede depende da impressora).";
    }

    [RelayCommand]
    private void UndoAxisService(ComponentHealthItem? item)
    {
        if (item?.CanUndoAxisService != true || App.Accounts?.AllowAdmin("desfazer lubrificação", requestSignIn: true) != true) return;
        if (MessageBox.Show("Desfazer o último registro de lubrificação deste eixo?",
            "Desfazer lubrificação", MessageBoxButton.YesNo, MessageBoxImage.Question) == MessageBoxResult.Yes)
            _health.UndoAxisService(item);
    }

    public void ScheduleOnDate(ComponentHealthItem item, DateTime date)
    {
        if (App.Accounts?.AllowAdmin("agendar manutenção", requestSignIn: true) != true) return;
        App.Accounts.Audit($"Agendou {item.Title} para {date:dd/MM/yyyy} ({item.PrinterName}).");
        _health.ScheduleOn(item, date);
    }

    [RelayCommand]
    private async Task RecalculateAxisTravelAsync()
    {
        if (App.Accounts?.AllowAdmin("recalcular percurso", requestSignIn: true) != true) return;
        App.Accounts.Audit("Ação solicitada · recalcular percurso");
       
        await _analysisService.RefreshSavedFilesAsync();
        _recorder.UpdateHistoryWithAnalysis();
        _store.NotifyToast("Histórico e percurso recalculados.");
    }
    public async Task ImportFilesAsync(IEnumerable<string> paths)
    {
        if (App.Accounts?.AllowAdmin("importar G-code de manutenção", requestSignIn: true) != true) return;
        App.Accounts.Audit("Ação solicitada · importar G-code de manutenção");
       
        foreach (var path in paths)
        {
            try
            {
                // Associa a análise à impressora selecionada; assim os percursos entram no histórico correto.
                var a = await _analysisService.AnalyzeFileAsync(path, "Arquivo importado", printerId: SelectedHealthPrinter?.Id);
                _store.NotifyToast($"{a.FileName}: {a.Summary}");
            }
            catch (Exception ex)
            {
                _store.NotifyToast($"Não foi possível analisar {System.IO.Path.GetFileName(path)}: {ex.Message}", true);
            }
        }
        UpdatePendingAnalysis();
    }

    [RelayCommand] private void RemoveAnalysis(GcodeAnalysis? a) {
        if (App.Accounts?.AllowAdmin("remover análise de G-code", requestSignIn: true) != true) return;
        App.Accounts.Audit("Ação solicitada · remover análise de G-code");
        if (a != null) _analysisService.Remove(a); }

    [RelayCommand] private void HealthDone(ComponentHealthItem? item) {
        if (App.Accounts?.AllowAdmin("registrar manutenção realizada", requestSignIn: true) != true) return;
        App.Accounts.Audit("Ação solicitada · registrar manutenção realizada");
        if (item != null) _health.MarkDone(item); }
    [RelayCommand] private void HealthSchedule(ComponentHealthItem? item) {
        if (App.Accounts?.AllowAdmin("agendar manutenção", requestSignIn: true) != true) return;
        App.Accounts.Audit("Ação solicitada · agendar manutenção");
        if (item != null) _health.Schedule(item); }
    [RelayCommand] private void HealthClearSchedule(ComponentHealthItem? item) {
        if (App.Accounts?.AllowAdmin("limpar agendamento", requestSignIn: true) != true) return;
        App.Accounts.Audit("Ação solicitada · limpar agendamento");
        if (item != null) _health.ClearSchedule(item); }
    [RelayCommand] private void HealthToggleEdit(ComponentHealthItem? item)
    {
        if (App.Accounts?.AllowAdmin("ajustar manutenção", requestSignIn: true) != true) return;
        App.Accounts.Audit("Ação solicitada · ajustar manutenção");
       
        if (item == null) return;
        if (item.IsEditing) _health.ApplyEdit(item); else item.IsEditing = true;
    }

    partial void OnSelectedFilterChanged(string value) => ApplyFilter();

    public void Refresh()
    {
        if (SelectedHealthPrinter == null || !_store.Printers.Contains(SelectedHealthPrinter))
            SelectedHealthPrinter = _store.Printers.FirstOrDefault();
        else RebuildHealthGroups();
        _health.RecalculateAll();
        RebuildUpcoming();
        UpdatePendingAnalysis();
        _store.SyncMaintenanceHours();
        UpdateAxisTravelSummary();
        OverdueCount = _store.MaintenanceTasks.Count(t => t.DueStatus == MaintenanceDueStatus.Overdue);
        DueSoonCount = _store.MaintenanceTasks.Count(t => t.DueStatus == MaintenanceDueStatus.DueSoon);
        OkCount = _store.MaintenanceTasks.Count(t => t.DueStatus == MaintenanceDueStatus.Ok);
        ApplyFilter();
    }

    private void ApplyFilter()
    {
        FilteredTasks.Clear();
        var items = _store.MaintenanceTasks.Where(t => SelectedFilter switch
        {
            "Vencidas" => t.DueStatus == MaintenanceDueStatus.Overdue,
            "Próximas" => t.DueStatus == MaintenanceDueStatus.DueSoon,
            "Em dia" => t.DueStatus == MaintenanceDueStatus.Ok,
            _ => true
        }).OrderByDescending(t => t.DueStatus);

        foreach (var t in items) FilteredTasks.Add(t);
    }

    [RelayCommand]
    private void SaveTask()
    {
        if (App.Accounts?.AllowAdmin("salvar tarefa de manutenção", requestSignIn: true) != true) return;
        App.Accounts.Audit("Ação solicitada · salvar tarefa de manutenção");
       
        if (string.IsNullOrWhiteSpace(FormTitle))
        {
            _store.NotifyToast("Informe o título da tarefa de manutenção.", isError: true);
            return;
        }

        var printer = _store.Printers.FirstOrDefault(p => p.Id == FormPrinterId);
        var task = EditingId != null
            ? _store.MaintenanceTasks.FirstOrDefault(x => x.Id == EditingId) ?? new MaintenanceTask()
            : new MaintenanceTask { LastExecutedAt = DateTime.Now };

        task.PrinterId = printer?.Id ?? string.Empty;
        task.PrinterName = printer?.Name ?? "Todas / Geral";
        task.Title = FormTitle.Trim();
        task.Category = FormCategory;
        task.IntervalDays = Math.Max(1, FormIntervalDays);
        task.IntervalPrintHours = Math.Max(0, FormIntervalHours);
        task.CurrentPrinterHours = printer?.TotalPrintHours ?? 0;
        task.Notes = FormNotes.Trim();
        task.IsDemo = printer?.IsDemo ?? false;

        _store.SaveMaintenanceTask(task);
        ClearForm();
        Refresh();
    }

    [RelayCommand]
    private void LoadForEdit(MaintenanceTask? task)
    {
        if (task == null) return;
        EditingId = task.Id;
        FormPrinterId = task.PrinterId;
        FormTitle = task.Title;
        FormCategory = task.Category;
        FormIntervalDays = task.IntervalDays;
        FormIntervalHours = task.IntervalPrintHours;
        FormNotes = task.Notes;
    }

    [RelayCommand]
    private void ClearForm()
    {
        EditingId = null;
        FormTitle = "Limpeza da mesa";
        FormCategory = "Limpeza da mesa";
        FormIntervalDays = 14;
        FormIntervalHours = 50;
        FormNotes = string.Empty;
    }

    [RelayCommand]
    private void MarkExecuted(MaintenanceTask? task)
    {
        if (App.Accounts?.AllowAdmin("registrar execução de tarefa", requestSignIn: true) != true) return;
        App.Accounts.Audit("Ação solicitada · registrar execução de tarefa");
       
        if (task == null) return;
        _store.MarkMaintenanceDone(task);
        Refresh();
    }

    [RelayCommand]
    private void DeleteTask(MaintenanceTask? task)
    {
        if (App.Accounts?.AllowAdmin("remover tarefa de manutenção", requestSignIn: true) != true) return;
        App.Accounts.Audit("Ação solicitada · remover tarefa de manutenção");
       
        if (task == null) return;
        var res = MessageBox.Show($"Excluir tarefa '{task.Title}'?", "Confirmar exclusão",
            MessageBoxButton.YesNo, MessageBoxImage.Question);
        if (res != MessageBoxResult.Yes) return;
        _store.DeleteMaintenanceTask(task);
        Refresh();
    }
}
