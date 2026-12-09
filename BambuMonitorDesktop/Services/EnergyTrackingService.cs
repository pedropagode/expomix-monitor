using System.Globalization;
using BambuMonitor.Data.Repositories;
using BambuMonitor.Models;

namespace BambuMonitor.Services;

/// <summary>
/// Mede o tempo em que cada impressora esteve ligada (online) e imprimindo, e converte em kWh e R$
/// usando a potência configurada. O consumo é uma ESTIMATIVA por potência média (não há medidor).
/// </summary>
public sealed class EnergyTrackingService
{
    private const string StoreKey = "energy-usage";
    private readonly AppWorkspaceStore _store;
    private readonly JsonStoreRepository _json;
    private EnergyStoreData _data = new();
    private DateTime _lastTickUtc = DateTime.UtcNow;
    private DateTime _lastFlushUtc = DateTime.UtcNow;
    private bool _dirty;
    private bool _started;

    public EnergyTrackingService(AppWorkspaceStore store, JsonStoreRepository json)
    {
        _store = store;
        _json = json;
    }

    public void Start()
    {
        if (_started) return;
        _started = true;
        _data = _json.Load(StoreKey, () => new EnergyStoreData());
        Prune();
        _lastTickUtc = DateTime.UtcNow;
        _store.StateTicked += OnTick;
    }

    private static string DayKey(DateTime d) => d.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

    private void OnTick()
    {
        var now = DateTime.UtcNow;
        var dt = Math.Clamp((now - _lastTickUtc).TotalSeconds, 0, 30); // ignora suspensão/hibernação
        _lastTickUtc = now;
        if (dt <= 0) return;

        var key = DayKey(DateTime.Now);
        foreach (var p in _store.Printers)
        {
            bool online = p.Status is PrinterStatus.Idle or PrinterStatus.Printing
                or PrinterStatus.Preparing or PrinterStatus.Paused;
            if (!online) continue;

            if (!_data.Printers.TryGetValue(p.Id, out var days))
                _data.Printers[p.Id] = days = new();
            if (!days.TryGetValue(key, out var day))
                days[key] = day = new();

            day.OnSeconds += dt;
            if (p.Status is PrinterStatus.Printing or PrinterStatus.Preparing)
            {
                day.PrintSeconds += dt;
                day.PrintWattHours += EstimatePrintWatts(p, _store.Settings.Costs.DefaultPrinterWatts) * dt / 3600.0;
            }
            else if (_store.Settings.Costs.CountIdleEnergy)
                day.IdleWattHours += Math.Max(0, _store.Settings.Costs.DefaultIdleWatts) * dt / 3600.0;
            _dirty = true;
        }

        if (_dirty && (now - _lastFlushUtc).TotalSeconds >= 60) Flush();
    }

    public void Flush()
    {
        if (!_dirty) return;
        _json.Save(StoreKey, _data);
        _dirty = false;
        _lastFlushUtc = DateTime.UtcNow;
    }

    private void Prune()
    {
        var limit = DayKey(DateTime.Now.AddDays(-400));
        foreach (var days in _data.Printers.Values)
            foreach (var k in days.Keys.Where(k => string.CompareOrdinal(k, limit) < 0).ToList())
                days.Remove(k);
    }

    public (double OnSeconds, double PrintSeconds) GetUsage(string printerId, DateTime from, DateTime to)
    {
        if (!_data.Printers.TryGetValue(printerId, out var days)) return (0, 0);
        var a = DayKey(from);
        var b = DayKey(to);
        double on = 0, pr = 0;
        foreach (var kv in days)
        {
            if (string.CompareOrdinal(kv.Key, a) < 0 || string.CompareOrdinal(kv.Key, b) > 0) continue;
            on += kv.Value.OnSeconds;
            pr += kv.Value.PrintSeconds;
        }
        return (on, pr);
    }

    private static double EstimatePrintWatts(PrinterModel printer, double fallbackWatts)
    {
        double baseW = printer.PowerWatts > 0 ? printer.PowerWatts : Math.Max(1, fallbackWatts);
        double speed = Math.Clamp(printer.SpeedPercent ?? 100, 50, 166);
        double speedFactor = 0.90 + (speed / 100.0) * 0.10;
        double fans = (printer.CoolingFanPercent ?? 0) * 0.020
            + (printer.AuxiliaryFanPercent ?? 0) * 0.015
            + (printer.HeatbreakFanPercent ?? 0) * 0.010;
        return Math.Max(0, baseW * speedFactor + fans);
    }

    private double GetStoredKwh(string printerId, DateTime from, DateTime to)
    {
        if (!_data.Printers.TryGetValue(printerId, out var days)) return 0;
        var a = DayKey(from); var b = DayKey(to); double wh = 0;
        foreach (var kv in days)
            if (string.CompareOrdinal(kv.Key, a) >= 0 && string.CompareOrdinal(kv.Key, b) <= 0)
                wh += kv.Value.PrintWattHours + kv.Value.IdleWattHours;
        return wh / 1000.0;
    }

    public double ComputeKwh(PrinterModel printer, double onSeconds, double printSeconds)
    {
        var cs = _store.Settings.Costs;
        double printW = EstimatePrintWatts(printer, cs.DefaultPrinterWatts);
        double idleSec = Math.Max(0, onSeconds - printSeconds);
        double idleW = cs.CountIdleEnergy ? Math.Max(0, cs.DefaultIdleWatts) : 0;
        return (printSeconds * printW + idleSec * idleW) / 3_600_000.0;
    }

    public List<PrinterEnergyRow> BuildRows()
    {
        var today = DateTime.Today;
        var monthStart = new DateTime(today.Year, today.Month, 1);
        var tariff = Math.Max(0, _store.Settings.Costs.EnergyPricePerKwh);
        var rows = new List<PrinterEnergyRow>();

        foreach (var p in _store.Printers)
        {
            var (onD, prD) = GetUsage(p.Id, today, today);
            var (onM, prM) = GetUsage(p.Id, monthStart, today);
            double kD = GetStoredKwh(p.Id, today, today);
            double kM = GetStoredKwh(p.Id, monthStart, today);
            // Compatibilidade: dias registrados por versões antigas não possuem Wh acumulados.
            if (kD <= 0 && (onD > 0 || prD > 0)) kD = ComputeKwh(p, onD, prD);
            if (kM <= 0 && (onM > 0 || prM > 0)) kM = ComputeKwh(p, onM, prM);
            rows.Add(new PrinterEnergyRow
            {
                PrinterName = p.Name,
                IsDemo = p.IsDemo,
                OnHoursToday = onD / 3600.0,
                PrintHoursToday = prD / 3600.0,
                KwhToday = kD,
                CostToday = kD * tariff,
                OnHoursMonth = onM / 3600.0,
                PrintHoursMonth = prM / 3600.0,
                KwhMonth = kM,
                CostMonth = kM * tariff
            });
        }
        return rows;
    }
}
