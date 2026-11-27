using Pulsus.Core.Sensors;

namespace Pulsus.Core.Metrics;

/// <summary>
/// Turns the provider's raw readings into a <see cref="MetricSnapshot"/>. Lives on the polling thread.
/// A sensor that throws is reported once and then reads as missing, so one flaky device cannot
/// spam the log every second or take the other tiles down with it.
/// </summary>
public sealed class MetricSampler
{
    private readonly ISensorProvider _provider;
    private readonly Action<SensorId, Exception> _onFirstFailure;
    private readonly HashSet<SensorId> _failed = [];
    private readonly TurboHeuristic _turbo = new();
    private readonly int _cpuClockMaxSlot;
    // Cached once: passing the method group to Combine every tick would allocate a new delegate each time.
    private readonly Func<SensorId, float?> _read;

    public MetricSampler(ISensorProvider provider, MetricLayout layout, Action<SensorId, Exception> onFirstFailure)
    {
        _provider = provider;
        Layout = layout;
        _onFirstFailure = onFirstFailure;
        _read = SafeRead;
        _cpuClockMaxSlot = layout.FirstCpu is { } cpu ? layout.IndexOf(MetricKind.CpuClockMax, cpu.Id) : -1;
    }

    public MetricLayout Layout { get; }

    public MetricSnapshot CreateSnapshot() => new(Layout.ValueCount);

    /// <summary>Fills <paramref name="snapshot"/> from the provider's current values. Call after <see cref="ISensorProvider.Update"/>.</summary>
    public void Fill(MetricSnapshot snapshot, long sequence, DateTime nowUtc)
    {
        float[] values = snapshot.Values;
        IReadOnlyList<MetricSelection> slots = Layout.Slots;
        for (int i = 0; i < slots.Count; i++)
            values[i] = slots[i].Pick?.Combine(_read) ?? float.NaN;
        IReadOnlyList<CoreLoad> cores = Layout.CoreLoads;
        for (int i = 0; i < cores.Count; i++)
            values[slots.Count + i] = cores[i].Pick.Combine(_read) ?? float.NaN;

        float maxClock = _cpuClockMaxSlot >= 0 ? values[_cpuClockMaxSlot] : float.NaN;
        snapshot.Turbo = _turbo.Update(
            float.IsFinite(maxClock) ? maxClock : null,
            _provider.BaseClockMhz,
            _provider.ProcessorPerformancePercent);
        snapshot.Sequence = sequence;
        snapshot.TakenAtUtc = nowUtc;
    }

    private float? SafeRead(SensorId id)
    {
        try
        {
            return _provider.Read(id);
        }
        // Deliberately broad: hardware libraries throw whatever their vendor SDK throws, and the
        // contract here is "a broken sensor shows as missing", whatever the exception type.
        catch (Exception ex)
        {
            if (_failed.Add(id))
                _onFirstFailure(id, ex);
            return null;
        }
    }
}
