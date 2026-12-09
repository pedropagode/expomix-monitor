using BambuMonitor.Models;

namespace BambuMonitor.Services;

public sealed class ProjectCalculationService
{
    public ProjectSummary Calculate(ProjectModel p, CostSettings costs)
    {
        int ppp = Math.Max(1, p.PiecesPerPlate);
        int printers = Math.Max(1, p.PrinterCount);
        int totalPieces = p.Lots.Sum(l => Math.Max(0, l.Quantity));
        double plates = totalPieces / (double)ppp;
        double timePerPlate = p.TimePerPlateHours;

        // Tempo (planilha): total a 100% = tempo/placa × placas. Aceleração: X% inicial em velocidade
        // padrão e o restante a (boost%) de velocidade.
        double t100 = timePerPlate * plates;
        double slow = Math.Clamp(p.SlowPhasePercent, 0, 100) / 100.0;
        double boost = Math.Max(1.0, p.SpeedBoostPercent / 100.0);
        double tBoostSingle = t100 * (slow + (1.0 - slow) / boost);
        double tStdN = t100 / printers;
        double tBoostN = tBoostSingle / printers;

        // Filamento (planilha): (g × placas × peças/placa + g × peças/placa × reserva%) / 1000
        double kgBase = p.GramsPerPiece * plates * ppp / 1000.0;
        double kgReserve = p.GramsPerPiece * ppp * (Math.Max(0, p.ReservePercent) / 100.0) / 1000.0;
        double kg = kgBase + kgReserve;
        double costPerPlate = ppp * p.GramsPerPiece * p.PricePerKg / 1000.0;
        double filamentCost = costPerPlate * plates;

        // Energia e custo operacional: horas-máquina totais = tempo com aceleração numa só impressora
        // (somar o tempo de todas as impressoras dá o mesmo valor).
        double watts = p.PrinterWatts > 0 ? p.PrinterWatts : costs.DefaultPrinterWatts;
        double kwh = watts / 1000.0 * tBoostSingle;
        double energyCost = p.IncludeEnergy ? kwh * Math.Max(0, costs.EnergyPricePerKwh) : 0;
        double opCost = p.IncludeOperational ? tBoostSingle * Math.Max(0, costs.OperationalCostPerHour) : 0;

        double totalCost = filamentCost + energyCost + opCost;
        double margin = Math.Max(0, p.MarginPercent);
        double sale = totalCost * (1 + margin / 100.0);
        double perPiece = totalPieces > 0 ? sale / totalPieces : 0;

        // Progresso por lote (planilha: "Prontas / Faltam" — NENHUMA quando prontas ≥ total)
        var lots = p.Lots.Select(l =>
        {
            int missing = Math.Max(0, l.Quantity - l.Ready);
            double pct = l.Quantity > 0 ? Math.Min(100.0, l.Ready * 100.0 / l.Quantity) : 0;
            return new ProjectLotProgress
            {
                Name = l.Name,
                Quantity = l.Quantity,
                Ready = l.Ready,
                Missing = missing,
                Percent = pct,
                StatusText = missing < 1 ? "NENHUMA faltando" : $"Faltam {missing}"
            };
        }).ToList();

        int readyTotal = p.Lots.Sum(l => Math.Min(Math.Max(0, l.Ready), Math.Max(0, l.Quantity)));
        int missingTotal = Math.Max(0, totalPieces - readyTotal);
        double progress = totalPieces > 0 ? readyTotal * 100.0 / totalPieces : 0;

        double remainingHours = totalPieces > 0 ? tBoostN * (missingTotal / (double)totalPieces) : 0;
        var delivery = p.StartDate.Date.AddHours(tBoostN);

        var segments = new List<ProjectCostSegment>
        {
            new() { Label = "Filamento", Value = filamentCost, Hex = "#22C55E" },
            new() { Label = "Energia", Value = energyCost, Hex = "#F59E0B" },
            new() { Label = "Operacional", Value = opCost, Hex = "#38BDF8" },
            new() { Label = "Margem", Value = Math.Max(0, sale - totalCost), Hex = "#A855F7" }
        }.Where(s => s.Value > 0.004).ToList();

        var timeRows = new List<ProjectTimeRow>
        {
            new() { Label = "1 impressora · 100%", Hours = t100, MaxHours = t100, Display = ProjectMath.FormatShort(t100) },
            new() { Label = "1 impressora · com aceleração", Hours = tBoostSingle, MaxHours = t100, Display = ProjectMath.FormatShort(tBoostSingle) },
            new() { Label = $"{printers} impressoras · velocidade padrão", Hours = tStdN, MaxHours = t100, Display = ProjectMath.FormatShort(tStdN) },
            new() { Label = $"{printers} impressoras · com aceleração", Hours = tBoostN, MaxHours = t100, Display = ProjectMath.FormatShort(tBoostN) }
        };

        return new ProjectSummary
        {
            Title = string.IsNullOrWhiteSpace(p.Name) ? "Projeto" : p.Name.Trim(),
            ClientName = p.ClientName?.Trim() ?? string.Empty,
            DateDisplay = DateTime.Now.ToString("dd/MM/yyyy"),
            TotalPieces = totalPieces,
            Plates = plates,
            PlatesRounded = (int)Math.Ceiling(plates),
            PiecesPerPlate = ppp,
            PrinterCount = printers,
            Time100Hours = t100,
            TimeBoostSingleHours = tBoostSingle,
            TimeStandardNHours = tStdN,
            TimeBoostNHours = tBoostN,
            Time100Display = ProjectMath.FormatDuration(t100),
            TimeBoostSingleDisplay = ProjectMath.FormatDuration(tBoostSingle),
            TimeBoostNDisplay = ProjectMath.FormatDuration(tBoostN),
            DeliveryDisplay = delivery.ToString("dd/MM/yyyy HH:mm"),
            RemainingTimeDisplay = missingTotal <= 0 ? "Concluído" : ProjectMath.FormatDuration(remainingHours),
            FilamentKg = kg,
            FilamentKgBase = kgBase,
            CostPerPlate = costPerPlate,
            FilamentCost = filamentCost,
            EnergyKwh = kwh,
            EnergyCost = energyCost,
            OperationalCost = opCost,
            TotalCost = totalCost,
            SalePrice = sale,
            PricePerPiece = perPiece,
            Profit = sale - totalCost,
            MarginPercent = margin,
            ReadyTotal = readyTotal,
            MissingTotal = missingTotal,
            ProgressPercent = progress,
            LightTheme = p.ExportLightTheme,
            ShowCosts = p.ExportShowCosts,
            ShowMargin = p.ExportShowMargin,
            ShowTimes = p.ExportShowTimes,
            CostSegments = segments,
            Lots = lots,
            TimeRows = timeRows
        };
    }
}
