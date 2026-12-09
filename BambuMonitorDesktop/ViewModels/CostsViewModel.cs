using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using BambuMonitor.Models;
using BambuMonitor.Services;
using LiveChartsCore;
using LiveChartsCore.SkiaSharpView;
using LiveChartsCore.SkiaSharpView.Painting;
using SkiaSharp;

namespace BambuMonitor.ViewModels;

public partial class MaterialPriceItem : ObservableObject
{
    [ObservableProperty] private string material = string.Empty;
    [ObservableProperty] private double pricePerKg;
}

public partial class CostsViewModel : ObservableObject
{
    private readonly AppWorkspaceStore _store;
    private readonly CostCalculationService _costService;
    private readonly ThemeService _themeService;
    private readonly EnergyTrackingService _energy;

    [ObservableProperty] private double dailyCostBrl;
    [ObservableProperty] private double monthlyCostBrl;
    [ObservableProperty] private double avgCostPerPrintBrl;
    [ObservableProperty] private double totalFilamentGrams;
    [ObservableProperty] private double totalFilamentCostBrl;
    [ObservableProperty] private double totalEnergyCostBrl;
    [ObservableProperty] private double totalOperationalCostBrl;
    [ObservableProperty] private bool hasEstimatedData;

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

    [ObservableProperty] private ISeries[] printerCostSeries = [];
    [ObservableProperty] private Axis[] printerCostXAxes = [new Axis()];
    [ObservableProperty] private Axis[] printerCostYAxes = [new Axis()];
    [ObservableProperty] private ISeries[] costSplitPieSeries = [];

    public ObservableCollection<PrinterCostBreakdown> PrinterBreakdowns { get; } = [];
    public ObservableCollection<MaterialPriceItem> MaterialPrices { get; } = [];
    public ObservableCollection<PrinterEnergyRow> EnergyRows { get; } = [];

    public CostsViewModel(AppWorkspaceStore store, CostCalculationService costService, ThemeService themeService, EnergyTrackingService energy)
    {
        _energy = energy;
        _store = store;
        _costService = costService;
        _themeService = themeService;
        _store.CollectionsReloaded += Refresh;
        _themeService.ThemeChanged += _ => Refresh();
    }

    public void Refresh()
    {
        var cs = _store.Settings.Costs;
        EnergyPricePerKwh = cs.EnergyPricePerKwh;
        OperationalCostPerHour = cs.OperationalCostPerHour;
        DefaultPrinterWatts = cs.DefaultPrinterWatts;
        DefaultIdleWatts = cs.DefaultIdleWatts;
        CountIdleEnergy = cs.CountIdleEnergy;
        RefreshEnergy();

        MaterialPrices.Clear();
        foreach (var kv in cs.MaterialPricesPerKg.OrderBy(k => k.Key))
        {
            MaterialPrices.Add(new MaterialPriceItem { Material = kv.Key, PricePerKg = kv.Value });
        }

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
        TotalOperationalCostBrl = Math.Round(jobs.Sum(j => j.OperationalCostBrl), 2);
        HasEstimatedData = jobs.Any(j => j.IsConsumptionEstimated);

        PrinterBreakdowns.Clear();
        var breakdowns = _costService.BuildBreakdownByPrinter(jobs);
        foreach (var b in breakdowns) PrinterBreakdowns.Add(b);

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
                Name = "Energia + Operacional (R$)",
                Values = breakdowns.Select(x => Math.Round(x.EnergyCostBrl + x.OperationalCostBrl, 2)).ToArray(),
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
            new PieSeries<double> { Name = "Operacional", Values = [TotalOperationalCostBrl], InnerRadius = 46, Fill = new SolidColorPaint(ToSkColor(pal.StatusPaused)) }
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
    private void SaveCostSettings()
    {
        var cs = _store.Settings.Costs;
        cs.DefaultIdleWatts = Math.Max(0, DefaultIdleWatts);
        cs.CountIdleEnergy = CountIdleEnergy;
        cs.EnergyPricePerKwh = Math.Max(0, EnergyPricePerKwh);
        cs.OperationalCostPerHour = Math.Max(0, OperationalCostPerHour);
        cs.DefaultPrinterWatts = Math.Max(1, DefaultPrinterWatts);
        foreach (var item in MaterialPrices)
        {
            if (!string.IsNullOrWhiteSpace(item.Material))
                cs.MaterialPricesPerKg[item.Material.Trim().ToUpperInvariant()] = Math.Max(0, item.PricePerKg);
        }
        _store.SaveSettings();
        Refresh();
    }

    private static SKColor ToSkColor(string hex)
    {
        var c = ThemeService.ParseColor(hex);
        return new SKColor(c.R, c.G, c.B, c.A);
    }
}
