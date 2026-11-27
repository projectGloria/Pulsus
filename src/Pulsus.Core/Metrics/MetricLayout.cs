using Pulsus.Core.Sensors;

namespace Pulsus.Core.Metrics;

/// <summary>
/// The fixed set of metrics chosen for one enumeration. Each metric gets a slot index into
/// <see cref="MetricSnapshot.Values"/>, so the poller and the UI share plain arrays instead of dictionaries.
/// Immutable after construction, which makes it safe to hand from the polling thread to the UI.
/// </summary>
public sealed class MetricLayout
{
    private readonly Dictionary<(MetricKind, string), int> _index = [];

    public MetricLayout(SensorCatalog catalog, IReadOnlyList<MetricSelection> slots,
        IReadOnlyList<CoreLoad>? coreLoads = null)
    {
        Catalog = catalog;
        Slots = slots;
        CoreLoads = coreLoads ?? [];
        for (int i = 0; i < slots.Count; i++)
            _index.TryAdd((slots[i].Metric, slots[i].Device.Id), i);
    }

    public SensorCatalog Catalog { get; }
    public IReadOnlyList<MetricSelection> Slots { get; }

    /// <summary>Per-core loads of the first CPU, stored after the metric slots so one array still holds everything.</summary>
    public IReadOnlyList<CoreLoad> CoreLoads { get; }

    /// <summary>Length of <see cref="MetricSnapshot.Values"/>: metric slots, then core loads.</summary>
    public int ValueCount => Slots.Count + CoreLoads.Count;

    public int CoreLoadSlot(int index) => Slots.Count + index;

    /// <summary>Slot of a metric on a device, or -1 when that device has no such metric.</summary>
    public int IndexOf(MetricKind metric, string deviceId) =>
        _index.TryGetValue((metric, deviceId), out int i) ? i : -1;

    /// <summary>True when the slot exists and a sensor was found for it; false means the tile stays hidden.</summary>
    public bool HasSensor(int slot) => slot >= 0 && Slots[slot].Pick is not null;

    public HardwareDescriptor? FirstCpu =>
        SensorSelector.Devices(Catalog).FirstOrDefault(h => h.Kind == HardwareKind.Cpu);

    /// <summary>
    /// The GPU the widget shows when there is room for one: the pinned one if it is still present,
    /// otherwise a discrete card, since on hybrid laptops the integrated GPU is rarely the interesting one.
    /// </summary>
    public HardwareDescriptor? PrimaryGpu(string? pinnedId)
    {
        List<HardwareDescriptor> gpus = SensorSelector.Devices(Catalog).Where(h => h.Kind.IsGpu()).ToList();
        return gpus.FirstOrDefault(g => g.Id == pinnedId)
            ?? gpus.FirstOrDefault(g => g.Kind is HardwareKind.GpuNvidia or HardwareKind.GpuAmd)
            ?? gpus.FirstOrDefault();
    }
}
