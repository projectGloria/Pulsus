using Pulsus.Core.Sensors;

namespace Pulsus.Core.Metrics;

public enum Aggregation { Single, Max, Average }

/// <summary>The sensor(s) feeding one metric; several sources when the value is e.g. the max of all cores.</summary>
public sealed record SensorPick(IReadOnlyList<SensorId> Sources, Aggregation Aggregation)
{
    public static SensorPick Single(SensorId id) => new([id], Aggregation.Single);

    /// <summary>Combines current readings; null when no source has a value, so the tile hides instead of showing 0.</summary>
    public float? Combine(Func<SensorId, float?> read)
    {
        float sum = 0, max = float.MinValue;
        int count = 0;
        foreach (SensorId id in Sources)
        {
            if (read(id) is not { } v || !float.IsFinite(v)) continue;
            sum += v;
            max = Math.Max(max, v);
            count++;
        }
        if (count == 0) return null;
        return Aggregation == Aggregation.Average ? sum / count : max;
    }
}

/// <param name="Pick">Null when no usable sensor exists: the tile for this metric is hidden.</param>
/// <param name="Reason">Human-readable why, logged and shown on the Sensors page.</param>
public sealed record MetricSelection(MetricKind Metric, HardwareDescriptor Device, SensorPick? Pick, string Reason, bool IsOverride)
{
    public string OverrideKey => SensorSelector.OverrideKey(Metric, Device.Id);
}

/// <summary>Per-core usage built from LHM's "CPU Core #n Thread #m" loads; threads of one core are averaged.</summary>
public sealed record CoreLoad(int Core, SensorPick Pick);
