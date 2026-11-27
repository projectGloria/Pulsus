namespace Pulsus.Core.Sensors;

/// <summary>
/// Snapshot of every sensor found in one enumeration. Rebuilt from scratch on every enumeration
/// (startup, hot-plug) rather than patched, so a removed device can never leave a stale entry behind.
/// </summary>
public sealed class SensorCatalog
{
    private readonly Dictionary<SensorId, SensorDescriptor> _byId;

    /// <param name="ring0Available">
    /// False when the PawnIO driver is missing or blocked. LHM then reports CPU power and clocks as 0
    /// instead of null, so the selector needs to know to distrust those zeros.
    /// </param>
    public SensorCatalog(IEnumerable<HardwareDescriptor> hardware, IEnumerable<SensorDescriptor> sensors, bool ring0Available)
    {
        Hardware = hardware.ToList();
        Sensors = sensors.ToList();
        Ring0Available = ring0Available;
        _byId = new Dictionary<SensorId, SensorDescriptor>();
        foreach (SensorDescriptor s in Sensors)
            _byId.TryAdd(s.Id, s); // LHM repeats some names on one device (e.g. six "D3D Copy"); first wins.
    }

    public IReadOnlyList<HardwareDescriptor> Hardware { get; }
    public IReadOnlyList<SensorDescriptor> Sensors { get; }
    public bool Ring0Available { get; }

    public SensorDescriptor? Find(SensorId id) => _byId.GetValueOrDefault(id);

    public IEnumerable<SensorDescriptor> SensorsOf(string hardwareId, SensorKind kind) =>
        Sensors.Where(s => s.Kind == kind && s.HardwareId == hardwareId);

    public IEnumerable<HardwareDescriptor> HardwareOf(Func<HardwareKind, bool> predicate) =>
        Hardware.Where(h => predicate(h.Kind));
}
