using System.Collections.ObjectModel;
using Microsoft.Win32;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using BambuMonitor.Models;
using BambuMonitor.Services;
using LiveChartsCore;
using LiveChartsCore.SkiaSharpView;
using LiveChartsCore.SkiaSharpView.Painting;
using SkiaSharp;

namespace BambuMonitor.ViewModels;

public partial class CostsViewModel : ObservableObject
{
    private readonly AppWorkspaceStore _store;
    private readonly CostCalculationService _costService;
    private readonly FilamentAccountingService _filamentAccounting;
    private GcodeAnalysis? _simulationAnalysis;
    private readonly ThemeService _themeService;
    private readonly EnergyTrackingService _energy;
    private readonly JobAnalysisService _analysis;

    [ObservableProperty] private double dailyCostBrl;
    [ObservableProperty] private double monthlyCostBrl;
    [ObservableProperty] private double avgCostPerPrintBrl;
    [ObservableProperty] private double totalFilamentGrams;
    [ObservableProperty] private double totalFilamentCostBrl;
    [ObservableProperty] private double totalEnergyCostBrl;
    [ObservableProperty] private double totalOperationalCostBrl;
    [ObservableProperty] private bool hasEstimatedData;
    [ObservableProperty] private double printerBreakdownMaxHeight = 160;

    [ObservableProperty] private double energyPricePerKwh;
    [ObservableProperty] private double operationalCostPerHour;
    [ObservableProperty] private double defaultPrinterWatts;

    [ObservableProperty] private double defaultIdleWatts;
    [ObservableProperty] private bool countIdleEnergy = true;
    [ObservableProperty] private double energyTodayCostBrl;
    [ObservableProperty] private double energyMonthCostBrl;
    [ObservableProperty] private double energyMonthKwh;
    [ObservableProperty] private double poweredOnHoursMonth;
    [ObservableProperty] private double printingHoursMonth;

    [ObservableProperty] private string simulationFileName = "Nenhum G-code importado";
    [ObservableProperty] private FilamentRollModel? simulationRoll;
    [ObservableProperty] private int pendingCostCount;
    public ObservableCollection<FilamentRollModel> SimulationRolls => _store.Filaments;
    [ObservableProperty] private double simulationDurationMinutes = 60;
    [ObservableProperty] private double simulationFilamentGrams;
    [ObservableProperty] private double simulationFilamentCostBrl;
    [ObservableProperty] private double simulationEnergyCostBrl;
    [ObservableProperty] private double simulationTotalCostBrl;
    [ObservableProperty] private string simulationStatus = "Importe um arquivo .3mf ou .gcode para simular o custo individual.";

    [ObservableProperty] private ISeries[] printerCostSeries = [];
    [ObservableProperty] private Axis[] printerCostXAxes = [new Axis()];
    [ObservableProperty] private Axis[] printerCostYAxes = [new Axis()];
    [ObservableProperty] private ISeries[] costSplitPieSeries = [];

    public ObservableCollection<PrinterCostBreakdown> PrinterBreakdowns { get; } = [];
    public ObservableCollection<PrinterEnergyRow> EnergyRows { get; } = [];

    public CostsViewModel(AppWorkspaceStore store, CostCalculationService costService, ThemeService themeService, EnergyTrackingService energy, JobAnalysisService analysis, FilamentAccountingService filamentAccounting)
    {
        _analysis = analysis;
        _energy = energy;
        _store = store;
        _filamentAccounting = filamentAccounting;
        _costService = costService;
        _themeService = themeService;
        _store.CollectionsReloaded += Refresh;
        _store.Jobs.CollectionChanged += (_, change) =>
        {
            if (change.Action == System.Collections.Specialized.NotifyCollectionChangedAction.Add)
                System.Windows.Application.Current?.Dispatcher.BeginInvoke(new Action(Refresh));
        };
        _themeService.ThemeChanged += _ => Refresh();
        _analysis.Changed += () => System.Windows.Application.Current?.Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.Background, new Action(Refresh));
    }

    public void Refresh()
    {
        var cs = _store.Settings.Costs;
        EnergyPricePerKwh = cs.EnergyPricePerKwh;
        DefaultPrinterWatts = cs.DefaultPrinterWatts;
        DefaultIdleWatts = cs.DefaultIdleWatts;
        CountIdleEnergy = cs.CountIdleEnergy;
        RefreshEnergy();


        var jobs = _store.Jobs.ToList();
        var today = jobs.Where(j => j.StartedAt.Date == DateTime.Today).ToList();
        var monthCutoff = new DateTime(DateTime.Today.Year, DateTime.Today.Month, 1);
        var month = jobs.Where(j => j.StartedAt.Date >= monthCutoff).ToList();

        DailyCostBrl = Math.Round(today.Sum(j => j.TotalCostBrl), 2);
        MonthlyCostBrl = Math.Round(month.Sum(j => j.TotalCostBrl), 2);
        AvgCostPerPrintBrl = jobs.Count > 0 ? Math.Round(jobs.Average(j => j.TotalCostBrl), 2) : 0;
        TotalFilamentGrams = Math.Round(jobs.Sum(j => j.FilamentGrams), 1);
        TotalFilamentCostBrl = Math.Round(jobs.Sum(j => j.FilamentCostBrl), 2);
        TotalEnergyCostBrl = Math.Round(jobs.Sum(j => j.EnergyCostBrl), 2);
        TotalOperationalCostBrl = 0;
        HasEstimatedData = jobs.Any(j => j.IsConsumptionEstimated);
        PendingCostCount = jobs.Count(j => j.HasPendingFilamentCost);

        PrinterBreakdowns.Clear();
        var breakdowns = _costService.BuildBreakdownByPrinter(jobs);
        foreach (var b in breakdowns) PrinterBreakdowns.Add(b);
        PrinterBreakdownMaxHeight = Math.Clamp(44 + PrinterBreakdowns.Count * 38, 82, 320);

        var pal = _store.Settings.Palette;
        var textColor = ToSkColor(pal.TextMuted);
        var borderColor = ToSkColor(pal.Border);

        PrinterCostSeries =
        [
            new ColumnSeries<double>
            {
                Name = "Filamento (R$)",
                Values = breakdowns.Select(x => x.FilamentCostBrl).ToArray(),
                Fill = new SolidColorPaint(ToSkColor(pal.ChartPrimary)),
                MaxBarWidth = 28
            },
            new ColumnSeries<double>
            {
                Name = "Energia (R$)",
                Values = breakdowns.Select(x => x.EnergyCostBrl).ToArray(),
                Fill = new SolidColorPaint(ToSkColor(pal.ChartSecondary)),
                MaxBarWidth = 28
            }
        ];
        PrinterCostXAxes = [ChartAxes.Category(breakdowns.Select(x => x.PrinterName).ToList(), textColor)];
        PrinterCostYAxes = [ChartAxes.Value(textColor, borderColor)];

        CostSplitPieSeries =
        [
            new PieSeries<double> { Name = "Filamento", Values = [TotalFilamentCostBrl], InnerRadius = 46, Fill = new SolidColorPaint(ToSkColor(pal.Primary)) },
            new PieSeries<double> { Name = "Energia", Values = [TotalEnergyCostBrl], InnerRadius = 46, Fill = new SolidColorPaint(ToSkColor(pal.Secondary)) },
        ];
    }

    public void RefreshEnergy()
    {
        EnergyRows.Clear();
        foreach (var r in _energy.BuildRows()) EnergyRows.Add(r);
        EnergyTodayCostBrl = Math.Round(EnergyRows.Sum(r => r.CostToday), 2);
        EnergyMonthCostBrl = Math.Round(EnergyRows.Sum(r => r.CostMonth), 2);
        EnergyMonthKwh = Math.Round(EnergyRows.Sum(r => r.KwhMonth), 2);
        PoweredOnHoursMonth = Math.Round(EnergyRows.Sum(r => r.OnHoursMonth), 1);
        PrintingHoursMonth = Math.Round(EnergyRows.Sum(r => r.PrintHoursMonth), 1);
    }



    [RelayCommand]
    private async Task ImportSimulationGcodeAsync()
    {
        var dlg = new Microsoft.Win32.OpenFileDialog
        {
            Title = "Importar G-code para simulação de custo",
            Filter = "Arquivos Bambu (.3mf, .gcode.3mf, .gcode)|*.3mf;*.gcode.3mf;*.gcode|Todos os arquivos|*.*"
        };
        if (dlg.ShowDialog() != true) return;

        try
        {
            SimulationStatus = "Analisando G-code...";
            var result = await Task.Run(() => _analysis.AnalyzeFile(dlg.FileName, "Simulador de custo"));
            _simulationAnalysis = result;
            SimulationFileName = result.FileName;
            SimulationFilamentGrams = result.TotalGrams;
            SimulationStatus = result.TotalGrams > 0
                ? $"Arquivo analisado · {result.TotalGrams:0.0} g · {result.Colors} cor(es) · {result.Cuts} corte(s)."
                : "Arquivo analisado, mas não contém peso de filamento legível nos metadados. Informe o consumo manualmente.";
            RecalculateSimulation();
        }
        catch (Exception ex)
        {
            SimulationStatus = "Falha ao analisar o arquivo.";
            _store.NotifyToast($"Não foi possível importar o G-code: {ex.Message}", true);
        }
    }

    [RelayCommand]
    private void RecalculateSimulation()
    {
        var grams = Math.Max(0, SimulationFilamentGrams);
        var minutes = (int)Math.Round(Math.Max(0, SimulationDurationMinutes));
        var (fc, ec, _, _) = _costService.CalculateJobCost(
            grams, minutes, SimulationRoll?.Material ?? "", null, _store.Settings.Costs, SimulationRoll?.PricePerKg,
            isConsumptionEstimated: false);
        if (grams > 0 && (SimulationRoll?.PricePerKg ?? 0) <= 0) SimulationStatus = "Selecione um rolo com preço cadastrado para o cálculo manual.";
        if (_simulationAnalysis is { } analysis && Math.Abs(analysis.TotalGrams - grams) < 0.01)
        {
            var charges = _filamentAccounting.Preview(analysis);
            if (charges.Count > 0)
            {
                fc = Math.Round(charges.Sum(c => c.Cost ?? 0), 2, MidpointRounding.AwayFromZero);
                SimulationStatus = string.Join(Environment.NewLine, charges.Select(c =>
                    $"{c.Description} · {c.Grams:0.##} g × {(c.PricePerKg is double price ? $"R$ {price:0.00}/kg" : "preço pendente")}"));
            }
        }
        SimulationFilamentCostBrl = fc;
        SimulationEnergyCostBrl = ec;
        SimulationTotalCostBrl = Math.Round(fc + ec, 2);
    }

    [RelayCommand]
    private void SaveCostSettings()
    {
        if (App.Accounts?.AllowAdmin("salvar custos") != true) return;
        App.Accounts.Audit("Ação solicitada · salvar custos");
       
        var cs = _store.Settings.Costs;
        cs.DefaultIdleWatts = Math.Max(0, DefaultIdleWatts);
        cs.CountIdleEnergy = CountIdleEnergy;
        cs.EnergyPricePerKwh = Math.Max(0, EnergyPricePerKwh);
        cs.DefaultPrinterWatts = Math.Max(1, DefaultPrinterWatts);
        _store.SaveSettings();
        Refresh();
    }

    private static SKColor ToSkColor(string hex)
    {
        var c = ThemeService.ParseColor(hex);
        return new SKColor(c.R, c.G, c.B, c.A);
    }
}
