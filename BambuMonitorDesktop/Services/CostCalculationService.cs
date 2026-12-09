using BambuMonitor.Models;

namespace BambuMonitor.Services;

public sealed class CostCalculationService
{
    public (double FilamentCost, double EnergyCost, double OperationalCost, bool IsEstimated) CalculateJobCost(
        double filamentGrams,
        int durationMinutes,
        string material,
        PrinterModel? printer,
        CostSettings settings,
        double? overridePricePerKg = null,
        bool isConsumptionEstimated = true)
    {
        double priceKg = overridePricePerKg
            ?? (settings.MaterialPricesPerKg.TryGetValue(material, out var matPrice) ? matPrice
                : printer?.DefaultFilamentCostPerKg ?? 110.0);

        double filamentCost = (Math.Max(0, filamentGrams) / 1000.0) * priceKg;
        double hours = Math.Max(0, durationMinutes) / 60.0;
        double watts = printer?.PowerWatts > 0 ? printer.PowerWatts : settings.DefaultPrinterWatts;
        double energyKwh = (watts / 1000.0) * hours;
        double energyCost = energyKwh * Math.Max(0, settings.EnergyPricePerKwh);
        double operationalCost = hours * Math.Max(0, settings.OperationalCostPerHour);

        return (
            Math.Round(filamentCost, 2),
            Math.Round(energyCost, 2),
            Math.Round(operationalCost, 2),
            isConsumptionEstimated);
    }

    public List<PrinterCostBreakdown> BuildBreakdownByPrinter(IEnumerable<PrintJobRecord> jobs)
    {
        return jobs
            .GroupBy(j => j.PrinterName)
            .Select(g => new PrinterCostBreakdown
            {
                PrinterName = g.Key,
                JobsCount = g.Count(),
                TotalHours = Math.Round(g.Sum(x => x.DurationMinutes) / 60.0, 2),
                FilamentGrams = Math.Round(g.Sum(x => x.FilamentGrams), 1),
                FilamentCostBrl = Math.Round(g.Sum(x => x.FilamentCostBrl), 2),
                EnergyCostBrl = Math.Round(g.Sum(x => x.EnergyCostBrl), 2),
                OperationalCostBrl = Math.Round(g.Sum(x => x.OperationalCostBrl), 2),
                HasEstimatedValues = g.Any(x => x.IsConsumptionEstimated)
            })
            .OrderByDescending(x => x.TotalCostBrl)
            .ToList();
    }
}
