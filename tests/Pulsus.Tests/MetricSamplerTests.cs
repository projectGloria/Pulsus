using Pulsus.Core.Metrics;
using Pulsus.Core.Sensors;
using Pulsus.Core.Settings;
using static Pulsus.Tests.CatalogFixture;

namespace Pulsus.Tests;

public class MetricSamplerTests
{
    /// <summary>Serves fixed values from a dictionary; ids listed in <see cref="Throwing"/> fail like a broken vendor SDK.</summary>
    private sealed class FakeProvider : ISensorProvider
    {
        public Dictionary<SensorId, float?> Values { get; } = [];
        public HashSet<SensorId> Throwing { get; } = [];
        public float? ProcessorPerformancePercent { get; set; }
        public double? BaseClockMhz { get; set; }
        public bool IsDemo => false;
        public string? DegradedReason => null;
        public SensorCatalog Open() => throw new NotSupportedException();
        public void Update() { }
        public void Dispose() { }

        public float? Read(SensorId id) =>
            Throwing.Contains(id) ? throw new InvalidOperationException("device gone") : Values.GetValueOrDefault(id);
    }

    private static (MetricSampler sampler, FakeProvider provider, List<SensorId> failures) Create(SensorCatalog catalog)
    {
        var provider = new FakeProvider();
        foreach (SensorDescriptor s in catalog.Sensors)
            provider.Values[s.Id] = s.Value;
        var failures = new List<SensorId>();
        var layout = new MetricLayout(catalog, SensorSelector.SelectAll(catalog));
        return (new MetricSampler(provider, layout, (id, _) => failures.Add(id)), provider, failures);
    }

    private static float ValueOf(MetricSampler sampler, MetricSnapshot snap, MetricKind metric, string deviceId) =>
        snap.Values[sampler.Layout.IndexOf(metric, deviceId)];

    [Fact]
    public void Fills_live_values_and_nan_for_metrics_without_a_sensor()
    {
        var (sampler, provider, _) = Create(IntelLaptop(withRing0: false).Build(ring0Available: false));
        provider.Values[new SensorId(NvidiaId, SensorKind.Temperature, "GPU Core")] = 64;
        MetricSnapshot snap = sampler.CreateSnapshot();

        sampler.Fill(snap, 7, DateTime.UnixEpoch);

        Assert.Equal(64, ValueOf(sampler, snap, MetricKind.GpuTemperature, NvidiaId));
        Assert.Equal(41.11f, ValueOf(sampler, snap, MetricKind.CpuLoad, IntelCpuId));
        Assert.True(float.IsNaN(ValueOf(sampler, snap, MetricKind.CpuTemperature, IntelCpuId)));
        Assert.Equal(7, snap.Sequence);
    }

    [Fact]
    public void A_sensor_going_null_shows_nan_not_its_last_value()
    {
        var (sampler, provider, _) = Create(IntelLaptop(withRing0: false).Build(ring0Available: false));
        MetricSnapshot snap = sampler.CreateSnapshot();
        sampler.Fill(snap, 1, DateTime.UnixEpoch);

        provider.Values[new SensorId(NvidiaId, SensorKind.Load, "GPU Core")] = null;
        sampler.Fill(snap, 2, DateTime.UnixEpoch);

        Assert.True(float.IsNaN(ValueOf(sampler, snap, MetricKind.GpuLoad, NvidiaId)));
    }

    [Fact]
    public void Throwing_sensor_reads_as_missing_and_is_reported_once()
    {
        var (sampler, provider, failures) = Create(IntelLaptop(withRing0: false).Build(ring0Available: false));
        var broken = new SensorId(NvidiaId, SensorKind.Temperature, "GPU Core");
        provider.Throwing.Add(broken);
        MetricSnapshot snap = sampler.CreateSnapshot();

        for (int i = 0; i < 5; i++)
            sampler.Fill(snap, i, DateTime.UnixEpoch);

        Assert.Equal([broken], failures);
        Assert.True(float.IsNaN(ValueOf(sampler, snap, MetricKind.GpuTemperature, NvidiaId)));
        Assert.Equal(33, ValueOf(sampler, snap, MetricKind.GpuLoad, NvidiaId)); // neighbours unaffected
    }

    [Fact]
    public void Turbo_uses_max_core_clock_when_available()
    {
        var (sampler, provider, _) = Create(IntelLaptop(withRing0: true).Build(ring0Available: true));
        provider.BaseClockMhz = 2300;
        MetricSnapshot snap = sampler.CreateSnapshot();

        sampler.Fill(snap, 1, DateTime.UnixEpoch); // fixture max core clock is 3600 MHz

        Assert.Equal(TurboState.On, snap.Turbo);
    }

    [Fact]
    public void Turbo_falls_back_to_processor_performance_without_clocks()
    {
        var (sampler, provider, _) = Create(IntelLaptop(withRing0: false).Build(ring0Available: false));
        provider.BaseClockMhz = 2300;
        provider.ProcessorPerformancePercent = 97.5f;
        MetricSnapshot snap = sampler.CreateSnapshot();

        sampler.Fill(snap, 1, DateTime.UnixEpoch);

        Assert.Equal(TurboState.Off, snap.Turbo);
    }

    [Fact]
    public void Primary_gpu_prefers_pinned_then_discrete()
    {
        SensorCatalog catalog = IntelLaptop(withRing0: false).Build(ring0Available: false);
        var layout = new MetricLayout(catalog, SensorSelector.SelectAll(catalog));

        Assert.Equal(NvidiaId, layout.PrimaryGpu(null)!.Id);
        Assert.Equal(IntelGpuId, layout.PrimaryGpu(IntelGpuId)!.Id);
        Assert.Equal(NvidiaId, layout.PrimaryGpu("/gpu-amd/9")!.Id); // pinned card removed
        Assert.Equal(IntelCpuId, layout.FirstCpu!.Id);
    }

    [Fact]
    public void Settings_overrides_parse_and_report_bad_entries()
    {
        var settings = new PulsusSettings
        {
            SensorOverrides =
            {
                ["CpuTemperature@/intelcpu/0"] = "/intelcpu/0|Temperature|Core Max",
                ["GpuLoad@/gpu-nvidia/0"] = "garbage",
            },
        };

        Dictionary<string, SensorId> parsed = settings.ParseSensorOverrides(out List<string> invalid);

        Assert.Equal("Core Max", parsed["CpuTemperature@/intelcpu/0"].Name);
        Assert.Equal(["GpuLoad@/gpu-nvidia/0"], invalid);
    }
}
