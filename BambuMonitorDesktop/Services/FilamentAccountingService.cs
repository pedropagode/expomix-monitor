using System.Text.Json;
using BambuMonitor.Data;
using BambuMonitor.Models;
using Microsoft.Data.Sqlite;

namespace BambuMonitor.Services;

public sealed class FilamentAccountingService(AppDbContext db, AppWorkspaceStore store,
    PrinterFilamentAssignments assignments, LoggingService logger)
{
    private List<VooltProduct>? _catalog;

    public void RefreshCatalog() => _catalog = assignments.Products();

    public void Finalize(PrintJobRecord job, GcodeAnalysis analysis)
    {
        if (job.Outcome != JobOutcome.Completed || !analysis.AccountingPlateConfirmed || (job.FilamentBreakdownJson != null && !job.HasPendingFilamentCost) || analysis.FilamentUsage.Count == 0 ||
            Math.Abs(analysis.FilamentUsage.Sum(u => u.Grams) - analysis.TotalGrams) > 0.02 ||
            job.FilamentSlotSnapshotJson != null && analysis.JobId != job.Id) return;

        using var conn = db.CreateConnection();
        using var tx = conn.BeginTransaction();
        using var command = conn.CreateCommand();
        command.Transaction = tx;
        command.Parameters.AddWithValue("$id", job.Id);
        command.CommandText = "SELECT FilamentBreakdownJson FROM PrintJobs WHERE Id=$id AND Outcome=$completed;";
        command.Parameters.AddWithValue("$completed", (int)JobOutcome.Completed);
        var existing = command.ExecuteScalar();
        if (existing == null) return;
        var previous = existing is string journal ? JsonSerializer.Deserialize<List<FilamentCharge>>(journal) : null;
        if (previous != null && previous.All(c => c.PricePerKg.HasValue)) return;

        var slots = job.FilamentSlotSnapshotJson == null
            ? [] : JsonSerializer.Deserialize<List<FilamentSlotIdentity>>(job.FilamentSlotSnapshotJson) ?? [];
        var stock = ReadStock(conn, tx);
        var originalBalances = stock.ToDictionary(s => s.Id, s => s.Grams);
        var catalog = _catalog ??= assignments.Products();
        var charges = previous == null
            ? analysis.FilamentUsage.Select(u => Charge(job, u, slots, stock, catalog, analysis.FilamentUsage.Count == 1, allowDebit: true)).ToList()
            : previous.Select(c =>
            {
                if (c.PricePerKg.HasValue) return c;
                var usage = analysis.FilamentUsage.FirstOrDefault(u => u.Tool == c.Tool);
                if (usage == null || Math.Abs(usage.Grams - c.Grams) > 0.01) return c;
                var candidate = Charge(job, usage, slots, stock, catalog, analysis.FilamentUsage.Count == 1, allowDebit: false);
                return candidate.PricePerKg.HasValue
                    ? c with { PricePerKg = candidate.PricePerKg, Cost = candidate.Cost, MatchSource = candidate.MatchSource,
                        Estimated = candidate.Estimated }
                    : c;
            }).ToList();
        if (previous != null && charges.SequenceEqual(previous)) return;
        var breakdown = JsonSerializer.Serialize(charges);
        var cost = Math.Round(charges.Sum(c => c.Cost ?? 0), 2, MidpointRounding.AwayFromZero);
        var grams = charges.Sum(c => c.Grams);
        var estimated = charges.Any(c => c.Estimated);
        foreach (var row in stock.Where(r => r.Grams != originalBalances[r.Id]))
        {
            using var update = conn.CreateCommand();
            update.Transaction = tx;
            update.CommandText = """
                UPDATE Filaments SET RemainingGrams=$grams,
                    RollsCount=CASE WHEN $grams=0 THEN 0 ELSE RollsCount END WHERE Id=$id;
                """;
            update.Parameters.AddWithValue("$grams", row.Grams);
            update.Parameters.AddWithValue("$id", row.Id);
            update.ExecuteNonQuery();
        }

        command.CommandText = """
            UPDATE PrintJobs SET FilamentCostBrl=$cost, FilamentGrams=$grams, FilamentSource=$source,
                IsConsumptionEstimated=$estimated, FilamentBreakdownJson=$details WHERE Id=$id;
            """;
        command.Parameters.AddWithValue("$cost", cost);
        command.Parameters.AddWithValue("$grams", grams);
        command.Parameters.AddWithValue("$source", estimated ? "estimate" : "file");
        command.Parameters.AddWithValue("$estimated", estimated);
        command.Parameters.AddWithValue("$details", breakdown);
        command.ExecuteNonQuery();
        tx.Commit();

        job.FilamentCostBrl = cost;
        job.FilamentGrams = grams;
        job.FilamentSource = estimated ? "estimate" : "file";
        job.IsConsumptionEstimated = estimated;
        job.FilamentBreakdownJson = breakdown;
        var stockChanged = false;
        foreach (var row in stock.Where(r => r.Grams != originalBalances[r.Id]))
        {
            var model = store.Filaments.FirstOrDefault(f => f.Id == row.Id);
            if (model == null) continue;
            model.RemainingGrams = row.Grams;
            if (row.Grams == 0) model.RollsCount = 0;
            model.NotifyDerived();
            stockChanged = true;
        }
        if (stockChanged) store.NotifyFilamentStockChanged();
        logger.Info("Estoque", $"{job.JobName}: {charges.Sum(x => x.StockDeductedGrams):0.##} g baixados, custo de filamento R$ {cost:0.00}.");
    }

    public IReadOnlyList<FilamentCharge> Preview(GcodeAnalysis analysis)
    {
        if (analysis.FilamentUsage.Count == 0) return [];
        using var conn = db.CreateConnection();
        using var tx = conn.BeginTransaction();
        var stock = ReadStock(conn, tx);
        var catalog = _catalog ??= assignments.Products();
        return analysis.FilamentUsage.Select(u => Charge(new PrintJobRecord(), u, [], stock, catalog,
            analysis.FilamentUsage.Count == 1, allowDebit: false)).ToList();
    }

    private FilamentCharge Charge(PrintJobRecord job, FilamentUsage usage, List<FilamentSlotIdentity> slots,
        List<StockRow> stock, List<VooltProduct> catalog, bool singleMaterial, bool allowDebit)
    {
        var profile = usage.Profile;
        var hex = FilamentProfiles.Hex(usage.Hex);
        var matchedSlots = slots.Where(s => s.ProductSku is { Length: > 0 } &&
            FilamentProfiles.Compatible(profile, s.Material) &&
                        (hex != null && (s.GcodeHex == hex || s.OriginalHex == hex || FilamentProfiles.Hex(s.PrimaryHex) == hex ||
                FilamentProfiles.Hex(s.SecondaryHex) == hex) || hex == null && singleMaterial && s.Active)).DistinctBy(s => s.ProductSku).ToList();
        var manual = matchedSlots.Count == 1 ? matchedSlots[0] : null;
        var exactCatalog = hex == null ? [] : catalog.Where(c => FilamentProfiles.Compatible(profile, FilamentProfiles.CatalogProfile(c)) &&
            FilamentProfiles.Hex(c.Hex) == hex).ToList();
        var suggested = exactCatalog.Count == 1 ? exactCatalog[0] : FilamentProfiles.Closest(catalog, profile, hex);
        List<StockRow> matches;
        if (manual != null)
        {
            matches = stock.Where(s => s.Sku == manual.ProductSku && FilamentProfiles.Compatible(manual.Profile, s.Profile)).ToList();
        }
        else if (matchedSlots.Count > 1 || hex == null)
        {
            matches = [];
        }
        else
        {
            matches = stock.Where(s => s.Hex == hex && FilamentProfiles.Compatible(profile, s.Profile)).ToList();
            // Different SKUs (or different manually named materials) sharing a swatch require a slot assignment.
            if (matches.Select(s => s.Sku.Length > 0 ? s.Sku : $"{s.Brand}|{s.Name}|{s.Profile}")
                .Distinct(StringComparer.OrdinalIgnoreCase).Skip(1).Any()) matches.Clear();
        }

        var prices = matches.Where(s => double.IsFinite(s.Price) && s.Price > 0).Select(s => s.Price).ToList();
        double? price = prices.Count == 0 ? null : prices.Average();
        double deducted = 0;
        if (allowDebit && !usage.Estimated && job.FilamentSlotSnapshotJson != null)
        {
            foreach (var row in matches)
            {
                var take = Math.Min(usage.Grams - deducted, row.Grams);
                if (take <= 0) continue;
                row.Grams = Math.Max(0, row.Grams - take);
                deducted += take;
            }
        }
        var name = manual?.ProductName ?? matches.FirstOrDefault()?.Name ?? suggested?.Color ?? (hex ?? "Cor não informada");
        var source = manual != null ? "Slot ajustado" : matches.Count > 0 ? "Tipo e cor exatos" :
            suggested != null ? "Cor de referência · sem identificação segura de estoque" : "Sem identificação de estoque";
        if (usage.Estimated) source += " · peso estimado";
        if (price == null) source += " · preço pendente";
        if (job.FilamentSlotSnapshotJson != null && !usage.Estimated && deducted + 0.001 < usage.Grams)
            source += " · baixa pendente ou saldo insuficiente";
        return new(usage.Tool, name, manual?.Profile ?? profile, manual?.PrimaryHex ?? hex, usage.Grams,
            price, usage.Grams * price / 1000, deducted, source, usage.Estimated);
    }

    private sealed class StockRow(string id, string name, string brand, string sku, string profile, string? hex, double grams, double price)
    {
        public string Id { get; } = id;
        public string Name { get; } = name;
        public string Brand { get; } = brand;
        public string Sku { get; } = sku;
        public string Profile { get; } = profile;
        public string? Hex { get; } = hex;
        public double Grams { get; set; } = grams;
        public double Price { get; } = price;
    }

    private static List<StockRow> ReadStock(SqliteConnection conn, SqliteTransaction tx)
    {
        using var cmd = conn.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText = """
            SELECT Id,ColorName,Brand,CatalogSku,Material,CatalogLine,ColorHex,RemainingGrams,PricePerKg
            FROM Filaments WHERE IsDemo=0 ORDER BY AcquiredDate,Id;
            """;
        using var reader = cmd.ExecuteReader();
        var result = new List<StockRow>();
        while (reader.Read())
        {
            var type = string.Join(" ", reader.GetString(4), reader.GetString(5)).Trim();
            result.Add(new(reader.GetString(0), reader.GetString(1), reader.GetString(2), reader.GetString(3),
                FilamentProfiles.Profile(type), FilamentProfiles.Hex(reader.GetString(6)), Math.Max(0, reader.GetDouble(7)), reader.GetDouble(8)));
        }
        return result;
    }
}