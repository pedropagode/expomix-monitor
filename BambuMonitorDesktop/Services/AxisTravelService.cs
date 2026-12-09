using BambuMonitor.Data.Repositories;
using BambuMonitor.Models;

namespace BambuMonitor.Services;

/// <summary>Contadores persistentes e isolados por impressora. Valores são distâncias de comando estimadas pelo G-code.</summary>
public sealed class AxisTravelService
{
    private const string StoreKey = "axis-travel-counters-v1";
    private readonly JsonStoreRepository _json;
    private readonly LoggingService _logger;
    private readonly object _gate = new();
    private Dictionary<string, AxisTravelCounter> _items = new(StringComparer.OrdinalIgnoreCase);
    private readonly HashSet<string> _processed = new(StringComparer.OrdinalIgnoreCase);
    private bool _loaded;
    public event Action? Changed;

    public AxisTravelService(JsonStoreRepository json, LoggingService logger) { _json = json; _logger = logger; }

    public void Start()
    {
        lock (_gate)
        {
            if (_loaded) return;
            _loaded = true;
            _items = _json.Load<List<AxisTravelCounter>>(StoreKey, () => [])
                .Where(x => !string.IsNullOrWhiteSpace(x.PrinterId))
                .GroupBy(x => x.PrinterId, StringComparer.OrdinalIgnoreCase)
                .ToDictionary(g => g.Key, g => g.Last(), StringComparer.OrdinalIgnoreCase);
        }
    }

    public AxisTravelCounter Get(string printerId)
    {
        Start();
        lock (_gate)
            return _items.TryGetValue(printerId, out var item)
                ? new AxisTravelCounter { PrinterId=item.PrinterId, PrinterName=item.PrinterName, SerialNumber=item.SerialNumber, XMillimeters=item.XMillimeters, YMillimeters=item.YMillimeters, ZMillimeters=item.ZMillimeters, AnalyzedJobs=item.AnalyzedJobs, UpdatedAt=item.UpdatedAt }
                : new AxisTravelCounter { PrinterId = printerId };
    }

    public void AddJob(PrinterModel printer, GcodeAnalysis analysis, double fraction, string jobToken)
    {
        Start();
        fraction = Math.Clamp(fraction, 0, 1);
        if (fraction <= 0 || string.IsNullOrWhiteSpace(jobToken)) return;
        lock (_gate)
        {
            if (!_processed.Add(printer.Id + "|" + jobToken)) return;
            if (!_items.TryGetValue(printer.Id, out var c)) _items[printer.Id] = c = new AxisTravelCounter { PrinterId = printer.Id };
            c.PrinterName = printer.Name;
            c.SerialNumber = printer.SerialNumber;
            c.XMillimeters += Math.Max(0, analysis.AxisXMillimeters) * fraction;
            c.YMillimeters += Math.Max(0, analysis.AxisYMillimeters) * fraction;
            c.ZMillimeters += Math.Max(0, analysis.AxisZMillimeters) * fraction;
            c.AnalyzedJobs++;
            c.UpdatedAt = DateTime.Now;
            _json.Save(StoreKey, _items.Values.ToList());
        }
        _logger.Info("AxisTravel", $"{printer.Name}: +X {analysis.AxisXMillimeters*fraction/1000:0.###}m, +Y {analysis.AxisYMillimeters*fraction/1000:0.###}m, +Z {analysis.AxisZMillimeters*fraction/1000:0.###}m");
        Changed?.Invoke();
    }
}
