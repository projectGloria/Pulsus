using Pulsus.Core.Sensors;

namespace Pulsus.Tests;

/// <summary>
/// Catalogs shaped like real LHM 0.9.6 output. Intel/NVIDIA names and identifiers are copied from the
/// Phase 1 dump of an i7-11800H + RTX 3060 Laptop; the AMD set is synthetic, following LHM's Ryzen naming.
/// </summary>
internal sealed class CatalogFixture
{
    private readonly List<HardwareDescriptor> _hardware = [];
    private readonly List<SensorDescriptor> _sensors = [];

    public CatalogFixture Hardware(string id, string name, HardwareKind kind)
    {
        _hardware.Add(new HardwareDescriptor(id, name, kind));
        return this;
    }

    public CatalogFixture Sensor(SensorKind kind, string name, float? value)
    {
        HardwareDescriptor hw = _hardware[^1];
        _sensors.Add(new SensorDescriptor(new SensorId(hw.Id, kind, name), hw.Name, hw.Kind, value));
        return this;
    }

    public SensorCatalog Build(bool ring0Available) => new(_hardware, _sensors, ring0Available);

    public const string IntelCpuId = "/intelcpu/0";
    public const string NvidiaId = "/gpu-nvidia/0";
    public const string IntelGpuId = "/gpu-intel-integrated/%5C%5C%3F%5CPCI%23VEN_8086%26DEV_9A60";
    public const string AmdCpuId = "/amdcpu/0";

    /// <param name="withRing0">False reproduces the non-elevated dump: temps/clocks null, power stuck at 0.</param>
    public static CatalogFixture IntelLaptop(bool withRing0)
    {
        var f = new CatalogFixture().Hardware(IntelCpuId, "11th Gen Intel Core i7-11800H", HardwareKind.Cpu);
        f.Sensor(SensorKind.Power, "CPU Package", withRing0 ? 45.2f : 0)
         .Sensor(SensorKind.Power, "CPU Cores", withRing0 ? 38.1f : 0);
        for (int c = 1; c <= 8; c++)
            f.Sensor(SensorKind.Clock, $"CPU Core #{c}", withRing0 ? 2800 + c * 100 : null);
        f.Sensor(SensorKind.Temperature, "Core Max", withRing0 ? 88 : null)
         .Sensor(SensorKind.Temperature, "Core Average", withRing0 ? 75 : null);
        for (int c = 1; c <= 8; c++)
            f.Sensor(SensorKind.Temperature, $"CPU Core #{c}", withRing0 ? 70 + c : null)
             .Sensor(SensorKind.Temperature, $"CPU Core #{c} Distance to TjMax", withRing0 ? 30 - c : null);
        f.Sensor(SensorKind.Temperature, "CPU Package", withRing0 ? 86 : null)
         .Sensor(SensorKind.Load, "CPU Total", 41.11f)
         .Sensor(SensorKind.Load, "CPU Core Max", 70.51f);
        for (int c = 1; c <= 8; c++)
            f.Sensor(SensorKind.Load, $"CPU Core #{c} Thread #1", 10 * c)
             .Sensor(SensorKind.Load, $"CPU Core #{c} Thread #2", 10 * c + 4);

        f.Hardware("/vram", "Virtual Memory", HardwareKind.VirtualMemory)
         .Sensor(SensorKind.Load, "Memory", 86.231f)
         .Sensor(SensorKind.Data, "Memory Used", 17.857f);
        f.Hardware("/ram", "Total Memory", HardwareKind.Memory)
         .Sensor(SensorKind.Load, "Memory", 77.39f)
         .Sensor(SensorKind.Data, "Memory Used", 12.157f)
         .Sensor(SensorKind.Data, "Memory Available", 3.552f);

        f.Hardware(NvidiaId, "NVIDIA GeForce RTX 3060 Laptop GPU", HardwareKind.GpuNvidia)
         .Sensor(SensorKind.Power, "GPU Package", 29.914f)
         .Sensor(SensorKind.Clock, "GPU Core", 787)
         .Sensor(SensorKind.Temperature, "GPU Core", 76)
         .Sensor(SensorKind.Temperature, "GPU Hot Spot", 79.156f)
         .Sensor(SensorKind.Load, "GPU Core", 33)
         .Sensor(SensorKind.Load, "D3D 3D", 20.342f)
         .Sensor(SensorKind.SmallData, "GPU Memory Used", 1519)
         .Sensor(SensorKind.SmallData, "GPU Memory Total", 6144)
         .Sensor(SensorKind.SmallData, "D3D Dedicated Memory Used", 1377.195f);

        f.Hardware(IntelGpuId, "Intel(R) UHD Graphics", HardwareKind.GpuIntel)
         .Sensor(SensorKind.Power, "GPU Power", withRing0 ? 3.2f : 0)
         .Sensor(SensorKind.Load, "D3D 3D", 5.5f)
         .Sensor(SensorKind.SmallData, "D3D Shared Memory Used", 333.7f);

        f.Hardware("/nic/%7B606CA768%7D", "Wi-Fi", HardwareKind.Network)
         .Sensor(SensorKind.Throughput, "Upload Speed", 0)
         .Sensor(SensorKind.Throughput, "Download Speed", 0);
        f.Hardware("/nic/%7B02817AC9%7D", "Wi-Fi-QoS Packet Scheduler-0000", HardwareKind.Network)
         .Sensor(SensorKind.Throughput, "Upload Speed", 0);

        f.Hardware("/battery/BIF0_9_1", "BIF0_9", HardwareKind.Battery)
         .Sensor(SensorKind.Level, "Charge Level", 96.766f)
         .Sensor(SensorKind.Power, "Charge/Discharge Rate", 0);

        f.Hardware("/motherboard", "MSI MS-1581", HardwareKind.Motherboard);
        return f;
    }

    public static CatalogFixture AmdDesktop() =>
        new CatalogFixture()
            .Hardware(AmdCpuId, "AMD Ryzen 7 5800X", HardwareKind.Cpu)
            .Sensor(SensorKind.Temperature, "Core (Tctl)", 78)
            .Sensor(SensorKind.Temperature, "Core (Tctl/Tdie)", 68)
            .Sensor(SensorKind.Temperature, "CCD1 (Tdie)", 66)
            .Sensor(SensorKind.Power, "Package", 105.5f)
            .Sensor(SensorKind.Power, "Core #1 (SMU)", 9.1f)
            .Sensor(SensorKind.Voltage, "Core (SVI2 TFN)", 1.35f)
            .Sensor(SensorKind.Clock, "Core #1", 4700)
            .Sensor(SensorKind.Clock, "Core #2", 4500)
            .Sensor(SensorKind.Load, "CPU Total", 12)
            .Hardware("/lpc/nct6798d", "Nuvoton NCT6798D", HardwareKind.SuperIO)
            .Sensor(SensorKind.Fan, "Fan #1", 900)
            .Sensor(SensorKind.Fan, "CPU Fan", 1250)
            .Sensor(SensorKind.Voltage, "Vcore", 1.34f);
}
