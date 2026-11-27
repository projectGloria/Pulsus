namespace Pulsus.Core.Metrics;

/// <summary>
/// One poll's worth of values, laid out by <see cref="MetricLayout"/> slot. Allocated once and refilled
/// every tick, so steady-state polling produces no garbage for the GC to chase in an always-on process.
/// </summary>
public sealed class MetricSnapshot(int slotCount)
{
    /// <summary>NaN means "no reading this tick" (sensor failed or returned nothing), never a fake 0.</summary>
    public float[] Values { get; } = new float[slotCount];

    public TurboState Turbo { get; set; }

    public long Sequence { get; set; }

    public DateTime TakenAtUtc { get; set; }
}
