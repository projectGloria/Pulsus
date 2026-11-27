namespace Pulsus.Core.Sensors;

/// <summary>Mirrors LibreHardwareMonitor's SensorType so Core stays free of the LHM assembly.</summary>
public enum SensorKind
{
    Voltage, Current, Power, Clock, Temperature, Load, Frequency, Fan, Flow, Control,
    Level, Factor, Data, SmallData, Throughput, TimeSpan, Timing, Energy, Noise,
    Conductivity, Humidity, Other,
}

public enum HardwareKind
{
    Cpu, GpuNvidia, GpuAmd, GpuIntel, Memory, VirtualMemory, Motherboard, SuperIO,
    EmbeddedController, Storage, Network, Battery, Cooler, Psu, Other,
}

public static class HardwareKindExtensions
{
    public static bool IsGpu(this HardwareKind kind) =>
        kind is HardwareKind.GpuNvidia or HardwareKind.GpuAmd or HardwareKind.GpuIntel;
}
