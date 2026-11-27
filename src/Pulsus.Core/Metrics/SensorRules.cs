using System.Text.RegularExpressions;
using Pulsus.Core.Sensors;

namespace Pulsus.Core.Metrics;

internal sealed record NameRule(Regex Pattern, Aggregation Aggregation, string Label);

/// <param name="Owner">Which device kinds get this metric.</param>
/// <param name="Extra">Other hardware searched too, for readings that live on a different chip (CPU fan on Super I/O).</param>
internal sealed record MetricRule(MetricKind Metric, SensorKind Kind, Func<HardwareKind, bool> Owner,
    NameRule[] Ranked, Func<HardwareKind, bool>? Extra = null);

/// <summary>
/// Name rules, best first. Intel/NVIDIA names come from real LHM 0.9.6 output (i7-11800H, RTX 3060 Laptop,
/// UHD iGPU); the AMD names ("Core (Tctl/Tdie)", "Package", "CCDn (Tdie)") follow LHM's AMD sensor naming.
/// </summary>
internal static class SensorRules
{
    /// <summary>"CPU Core #3 Thread #2" (SMT) or "CPU Core #3" (no SMT); group 1 is the core number.</summary>
    public static readonly Regex CoreLoadName = new(@"^CPU Core #(\d+)(?: Thread #\d+)?$", RegexOptions.CultureInvariant);

    private static NameRule Exact(string name) =>
        new(new Regex("^" + Regex.Escape(name) + "$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant), Aggregation.Single, name);

    private static NameRule Many(string pattern, Aggregation agg, string label) =>
        new(new Regex(pattern, RegexOptions.IgnoreCase | RegexOptions.CultureInvariant), agg, label);

    private static bool Cpu(HardwareKind k) => k == HardwareKind.Cpu;
    private static bool Gpu(HardwareKind k) => k.IsGpu();
    private static bool Board(HardwareKind k) => k is HardwareKind.SuperIO or HardwareKind.EmbeddedController or HardwareKind.Motherboard;
    private static Func<HardwareKind, bool> Is(HardwareKind kind) => k => k == kind;

    private static readonly NameRule[] PerCoreTemp =
    [
        Many(@"^CPU Core #\d+$", Aggregation.Max, "CPU Core #n"),
        Many(@"^Core #\d+$", Aggregation.Max, "Core #n"),
        Many(@"^CCD\d+ \(Tdie\)$", Aggregation.Max, "CCDn (Tdie)"),
    ];

    public static readonly MetricRule[] All =
    [
        // Tdie before Tctl: on some Ryzen parts Tctl carries a fan-curve offset of up to +20 °C.
        new(MetricKind.CpuTemperature, SensorKind.Temperature, Cpu,
            [Exact("CPU Package"), Exact("Core (Tctl/Tdie)"), Exact("Core (Tdie)"), Exact("Core (Tctl)"), Exact("Core Max"), .. PerCoreTemp]),
        new(MetricKind.CpuHottestCore, SensorKind.Temperature, Cpu, [Exact("Core Max"), .. PerCoreTemp]),
        new(MetricKind.CpuLoad, SensorKind.Load, Cpu, [Exact("CPU Total")]),
        new(MetricKind.CpuClock, SensorKind.Clock, Cpu,
            [Many(@"^CPU Core #\d+$", Aggregation.Average, "CPU Core #n"), Many(@"^Core #\d+$", Aggregation.Average, "Core #n")]),
        // The busiest core's clock is what shows boost; the average dilutes it with parked cores.
        new(MetricKind.CpuClockMax, SensorKind.Clock, Cpu,
            [Many(@"^CPU Core #\d+$", Aggregation.Max, "CPU Core #n"), Many(@"^Core #\d+$", Aggregation.Max, "Core #n")]),
        // Only whole-package power: "CPU Cores" leaves out uncore and iGPU and would understate the draw.
        new(MetricKind.CpuPower, SensorKind.Power, Cpu, [Exact("CPU Package"), Exact("Package")]),
        new(MetricKind.CpuVoltage, SensorKind.Voltage, Cpu,
            [Exact("CPU Core"), Exact("Core (SVI2 TFN)"), Exact("Core (SVI3 TFN)"), Exact("Vcore"), Exact("CPU VCore")], Board),
        // No generic "Fan #1" fallback: guessing which header is the CPU fan would be showing made-up data.
        new(MetricKind.CpuFan, SensorKind.Fan, Cpu, [Many(@"^CPU( Fan)?( #?\d+)?$", Aggregation.Max, "CPU Fan")], Board),

        new(MetricKind.GpuTemperature, SensorKind.Temperature, Gpu, [Exact("GPU Core"), Exact("GPU Temperature")]),
        new(MetricKind.GpuHotspot, SensorKind.Temperature, Gpu, [Exact("GPU Hot Spot")]),
        // Integrated GPUs only expose D3D engine loads; "D3D 3D" is the closest to overall usage.
        new(MetricKind.GpuLoad, SensorKind.Load, Gpu, [Exact("GPU Core"), Exact("D3D 3D")]),
        new(MetricKind.GpuClock, SensorKind.Clock, Gpu, [Exact("GPU Core")]),
        new(MetricKind.GpuMemoryUsed, SensorKind.SmallData, Gpu,
            [Exact("GPU Memory Used"), Exact("D3D Dedicated Memory Used"), Exact("D3D Shared Memory Used")]),
        new(MetricKind.GpuMemoryTotal, SensorKind.SmallData, Gpu, [Exact("GPU Memory Total")]),
        new(MetricKind.GpuPower, SensorKind.Power, Gpu, [Exact("GPU Package"), Exact("GPU Power")]),
        new(MetricKind.GpuFan, SensorKind.Fan, Gpu, [Many(@"^GPU Fan( #?\d+)?$", Aggregation.Max, "GPU Fan")]),

        new(MetricKind.RamLoad, SensorKind.Load, Is(HardwareKind.Memory), [Exact("Memory")]),
        new(MetricKind.RamUsed, SensorKind.Data, Is(HardwareKind.Memory), [Exact("Memory Used")]),
        new(MetricKind.RamAvailable, SensorKind.Data, Is(HardwareKind.Memory), [Exact("Memory Available")]),

        new(MetricKind.NetUpload, SensorKind.Throughput, Is(HardwareKind.Network), [Exact("Upload Speed")]),
        new(MetricKind.NetDownload, SensorKind.Throughput, Is(HardwareKind.Network), [Exact("Download Speed")]),

        new(MetricKind.DiskTemperature, SensorKind.Temperature, Is(HardwareKind.Storage),
            [Exact("Composite Temperature"), Exact("Temperature"), Many(@"^Temperature #?\d+$", Aggregation.Max, "Temperature n")]),
        new(MetricKind.DiskActivity, SensorKind.Load, Is(HardwareKind.Storage), [Exact("Total Activity")]),
        new(MetricKind.DiskRead, SensorKind.Throughput, Is(HardwareKind.Storage), [Exact("Read Rate")]),
        new(MetricKind.DiskWrite, SensorKind.Throughput, Is(HardwareKind.Storage), [Exact("Write Rate")]),
        new(MetricKind.DiskUsedSpace, SensorKind.Load, Is(HardwareKind.Storage), [Exact("Used Space")]),

        new(MetricKind.BatteryCharge, SensorKind.Level, Is(HardwareKind.Battery), [Exact("Charge Level")]),
        new(MetricKind.BatteryRate, SensorKind.Power, Is(HardwareKind.Battery),
            [Exact("Charge/Discharge Rate"), Exact("Discharge Rate"), Exact("Charge Rate")]),
    ];

    public static MetricRule For(MetricKind metric) => All.First(r => r.Metric == metric);
}
