using LibreHardwareMonitor.Hardware;

namespace Pulsus.Sensors.Lhm;

/// <summary>Single place that decides which LHM subsystems are opened, so the dump and the live provider see the same tree.</summary>
public static class LhmComputerFactory
{
    public static Computer Create() => new()
    {
        IsCpuEnabled = true,
        IsGpuEnabled = true,
        IsMemoryEnabled = true,
        IsMotherboardEnabled = true,
        IsStorageEnabled = true,
        IsNetworkEnabled = true,
        IsBatteryEnabled = true,
        IsControllerEnabled = true,
        // USB power supplies (Corsair etc.) are rare and slow to probe; off until someone needs them.
        IsPsuEnabled = false,
    };
}

/// <summary>LHM only refreshes sensor values when Update() is called on each hardware node, including sub-hardware.</summary>
public sealed class UpdateVisitor : IVisitor
{
    public void VisitComputer(IComputer computer) => computer.Traverse(this);

    public void VisitHardware(IHardware hardware)
    {
        hardware.Update();
        foreach (IHardware sub in hardware.SubHardware)
            sub.Accept(this);
    }

    public void VisitSensor(ISensor sensor) { }

    public void VisitParameter(IParameter parameter) { }
}
