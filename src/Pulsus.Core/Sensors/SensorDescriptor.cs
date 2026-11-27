namespace Pulsus.Core.Sensors;

/// <param name="Value">The reading when the catalog was built; null means the sensor reported nothing.</param>
public sealed record SensorDescriptor(
    SensorId Id,
    string HardwareName,
    HardwareKind HardwareKind,
    float? Value)
{
    public string Name => Id.Name;
    public SensorKind Kind => Id.Kind;
    public string HardwareId => Id.HardwareId;
}

/// <summary>One physical device (a CPU, a GPU, a NIC...) as the selector sees it.</summary>
public sealed record HardwareDescriptor(string Id, string Name, HardwareKind Kind);
