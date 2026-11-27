using System.Diagnostics;
using Pulsus.Core.Sensors;

namespace Pulsus.Sensors.Demo;

/// <summary>
/// Invented, smoothly varying readings for screenshots and UI work on machines without sensors.
/// Only registered when Pulsus is started with --demo, and the UI labels it, so these numbers
/// can never be mistaken for real ones. Names follow LHM's so the normal selection rules apply.
/// </summary>
public sealed class DemoSensorProvider : ISensorProvider
{
    private const string Cpu = "/demo/cpu";
    private const string Gpu = "/demo/gpu";
    private const string Ram = "/demo/ram";

    private readonly Stopwatch _clock = Stopwatch.StartNew();
    private readonly Dictionary<SensorId, Func<double, float>> _signals = [];
    private readonly Dictionary<SensorId, float> _current = [];
    private readonly List<HardwareDescriptor> _hardware =
    [
        new(Cpu, "Demo CPU (not real data)", HardwareKind.Cpu),
        new(Gpu, "Demo GPU (not real data)", HardwareKind.GpuNvidia),
        new(Ram, "Demo memory (not real data)", HardwareKind.Memory),
    ];

    public DemoSensorProvider()
    {
        // Slow sines with different periods, so tiles move independently and cross warning thresholds now and then.
        Add(Cpu, SensorKind.Temperature, "CPU Package", t => Wave(t, 40, 62, 88));
        Add(Cpu, SensorKind.Load, "CPU Total", t => Wave(t, 23, 8, 92));
        Add(Cpu, SensorKind.Power, "CPU Package", t => Wave(t, 23, 12, 85));
        for (int core = 1; core <= 8; core++)
        {
            int c = core;
            Add(Cpu, SensorKind.Clock, $"CPU Core #{c}", t => Wave(t + c * 3, 17, 2000, 4600));
            Add(Cpu, SensorKind.Load, $"CPU Core #{c} Thread #1", t => Wave(t + c * 5, 11, 0, 100));
        }
        Add(Gpu, SensorKind.Temperature, "GPU Core", t => Wave(t, 55, 45, 83));
        Add(Gpu, SensorKind.Temperature, "GPU Hot Spot", t => Wave(t, 55, 55, 96));
        Add(Gpu, SensorKind.Load, "GPU Core", t => Wave(t, 31, 0, 99));
        Add(Gpu, SensorKind.Clock, "GPU Core", t => Wave(t, 31, 300, 1900));
        Add(Gpu, SensorKind.Power, "GPU Package", t => Wave(t, 31, 8, 115));
        Add(Gpu, SensorKind.SmallData, "GPU Memory Used", t => Wave(t, 70, 900, 5200));
        Add(Gpu, SensorKind.SmallData, "GPU Memory Total", _ => 6144);
        Add(Ram, SensorKind.Load, "Memory", t => Wave(t, 90, 45, 90));
        Add(Ram, SensorKind.Data, "Memory Used", t => Wave(t, 90, 7, 14));
        Add(Ram, SensorKind.Data, "Memory Available", t => 16 - Wave(t, 90, 7, 14));
        Update();
    }

    public float? ProcessorPerformancePercent { get; private set; }
    public double? BaseClockMhz => 2300;
    public bool IsDemo => true;
    public string? DegradedReason => null;

    public SensorCatalog Open()
    {
        var sensors = _signals.Keys.Select(id =>
        {
            HardwareDescriptor hw = _hardware.First(h => h.Id == id.HardwareId);
            return new SensorDescriptor(id, hw.Name, hw.Kind, _current[id]);
        });
        return new SensorCatalog(_hardware, sensors, ring0Available: true);
    }

    public void Update()
    {
        double t = _clock.Elapsed.TotalSeconds;
        foreach ((SensorId id, Func<double, float> signal) in _signals)
            _current[id] = signal(t);
        ProcessorPerformancePercent = Wave(t, 17, 80, 160);
    }

    public float? Read(SensorId id) => _current.TryGetValue(id, out float v) ? v : null;

    public void Dispose() { }

    private void Add(string hw, SensorKind kind, string name, Func<double, float> signal) =>
        _signals[new SensorId(hw, kind, name)] = signal;

    private static float Wave(double t, double periodSeconds, double min, double max) =>
        (float)(min + (max - min) * (0.5 + 0.5 * Math.Sin(2 * Math.PI * t / periodSeconds)));
}
