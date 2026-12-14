using BambuMonitor.Models;

namespace BambuMonitor.Services;

public sealed class AxisTravelService
{
    private ILookup<string, PrintJobRecord> _completed = Array.Empty<PrintJobRecord>()
        .ToLookup(job => job.PrinterId, StringComparer.OrdinalIgnoreCase);

    public event Action? Changed;

    public void Rebuild(IEnumerable<PrintJobRecord> jobs)
    {
        _completed = jobs.Where(job => !job.IsDemo && job.Outcome == JobOutcome.Completed &&
                job.AxisXMillimeters.HasValue)
            .DistinctBy(job => job.Id)
            .ToLookup(job => job.PrinterId, StringComparer.OrdinalIgnoreCase);
        Changed?.Invoke();
    }

    public AxisTravelCounter Get(string printerId, DateTime? since = null)
    {
        var counter = new AxisTravelCounter { PrinterId = printerId };
        foreach (var job in _completed[printerId])
        {
            if (since.HasValue && (job.EndedAt ?? job.StartedAt) <= since.Value) continue;
            counter.XMillimeters += job.AxisXMillimeters.GetValueOrDefault();
            counter.YMillimeters += job.AxisYMillimeters.GetValueOrDefault();
            counter.ZMillimeters += job.AxisZMillimeters.GetValueOrDefault();
            counter.AnalyzedJobs++;
        }
        return counter;
    }
}