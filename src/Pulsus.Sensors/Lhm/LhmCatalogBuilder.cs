using LibreHardwareMonitor.Hardware;
using Pulsus.Core.Sensors;

namespace Pulsus.Sensors.Lhm;

/// <summary>Translates LHM's live hardware tree into Core's LHM-free <see cref="SensorCatalog"/>.</summary>
public static class LhmCatalogBuilder
{
    public static SensorCatalog Build(IComputer computer, bool ring0Available)
    {
        var hardware = new List<HardwareDescriptor>();
        var sensors = new List<SensorDescriptor>();
        foreach (IHardware hw in computer.Hardware)
            Add(hw, hardware, sensors);
        return new SensorCatalog(hardware, sensors, ring0Available);
    }

    public static SensorId IdOf(ISensor sensor) =>
        new(sensor.Hardware.Identifier.ToString(), MapSensor(sensor.SensorType), sensor.Name);

    private static void Add(IHardware hw, List<HardwareDescriptor> hardware, List<SensorDescriptor> sensors)
    {
        string id = hw.Identifier.ToString();
        HardwareKind kind = MapHardware(hw.HardwareType, id);
        hardware.Add(new HardwareDescriptor(id, hw.Name, kind));
        foreach (ISensor s in hw.Sensors)
            sensors.Add(new SensorDescriptor(new SensorId(id, MapSensor(s.SensorType), s.Name), hw.Name, kind, s.Value));
        // Super I/O chips hang under the motherboard node; flatten so the selector can search them directly.
        foreach (IHardware sub in hw.SubHardware)
            Add(sub, hardware, sensors);
    }

    private static HardwareKind MapHardware(HardwareType type, string identifier) => type switch
    {
        HardwareType.Cpu => HardwareKind.Cpu,
        HardwareType.GpuNvidia => HardwareKind.GpuNvidia,
        HardwareType.GpuAmd => HardwareKind.GpuAmd,
        HardwareType.GpuIntel => HardwareKind.GpuIntel,
        // LHM reports the commit charge ("Virtual Memory") as a second Memory node; it is not RAM.
        HardwareType.Memory when identifier == "/vram" => HardwareKind.VirtualMemory,
        HardwareType.Memory => HardwareKind.Memory,
        HardwareType.Motherboard => HardwareKind.Motherboard,
        HardwareType.SuperIO => HardwareKind.SuperIO,
        HardwareType.EmbeddedController => HardwareKind.EmbeddedController,
        HardwareType.Storage => HardwareKind.Storage,
        HardwareType.Network => HardwareKind.Network,
        HardwareType.Battery => HardwareKind.Battery,
        HardwareType.Cooler => HardwareKind.Cooler,
        HardwareType.Psu => HardwareKind.Psu,
        _ => HardwareKind.Other,
    };

    // Same member names on both sides; parsing keeps this from silently drifting when LHM adds a type.
    private static SensorKind MapSensor(SensorType type) =>
        Enum.TryParse(type.ToString(), out SensorKind kind) ? kind : SensorKind.Other;
}
