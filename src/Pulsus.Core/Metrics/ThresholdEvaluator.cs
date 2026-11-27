namespace Pulsus.Core.Metrics;

public enum ThresholdLevel { Normal, Warning, Critical }

/// <param name="LowerIsWorse">True for metrics like battery charge, where the alarm is about running low.</param>
public sealed record Threshold(float Warning, float Critical, bool LowerIsWorse = false)
{
    public bool IsValid => float.IsFinite(Warning) && float.IsFinite(Critical)
        && (LowerIsWorse ? Critical <= Warning : Critical >= Warning);
}

/// <summary>Maps a reading to a colour level. Stateless; alert debouncing happens separately.</summary>
public static class ThresholdEvaluator
{
    /// <summary>Defaults sit below the vendors' throttle points so the warning colour shows before throttling starts.</summary>
    public static IReadOnlyDictionary<MetricKind, Threshold> Defaults { get; } = new Dictionary<MetricKind, Threshold>
    {
        [MetricKind.CpuTemperature] = new(80, 95),
        [MetricKind.CpuHottestCore] = new(85, 98),
        [MetricKind.CpuLoad] = new(85, 95),
        [MetricKind.GpuTemperature] = new(80, 90),
        [MetricKind.GpuHotspot] = new(90, 105),
        [MetricKind.GpuLoad] = new(90, 98),
        [MetricKind.RamLoad] = new(85, 95),
        [MetricKind.DiskTemperature] = new(55, 65),
        [MetricKind.DiskUsedSpace] = new(90, 97),
        [MetricKind.BatteryCharge] = new(20, 10, LowerIsWorse: true),
    };

    public static ThresholdLevel Evaluate(float value, Threshold? threshold)
    {
        if (threshold is null || !float.IsFinite(value)) return ThresholdLevel.Normal;
        if (threshold.LowerIsWorse)
            return value <= threshold.Critical ? ThresholdLevel.Critical
                : value <= threshold.Warning ? ThresholdLevel.Warning : ThresholdLevel.Normal;
        return value >= threshold.Critical ? ThresholdLevel.Critical
            : value >= threshold.Warning ? ThresholdLevel.Warning : ThresholdLevel.Normal;
    }

    /// <summary>User thresholds win; an invalid user entry (warning above critical) falls back to the default.</summary>
    public static Threshold? Resolve(MetricKind metric, IReadOnlyDictionary<MetricKind, Threshold>? user)
    {
        if (user is not null && user.TryGetValue(metric, out Threshold? t) && t.IsValid) return t;
        return Defaults.GetValueOrDefault(metric);
    }
}
