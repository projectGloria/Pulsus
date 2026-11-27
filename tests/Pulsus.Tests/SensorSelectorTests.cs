using Pulsus.Core.Metrics;
using Pulsus.Core.Sensors;
using static Pulsus.Tests.CatalogFixture;

namespace Pulsus.Tests;

public class SensorSelectorTests
{
    private static MetricSelection Pick(SensorCatalog catalog, MetricKind metric, string deviceId,
        IReadOnlyDictionary<string, SensorId>? overrides = null) =>
        SensorSelector.Select(catalog, metric, catalog.Hardware.Single(h => h.Id == deviceId), overrides);

    private static float? Value(SensorCatalog catalog, MetricSelection sel) =>
        sel.Pick?.Combine(id => catalog.Find(id)?.Value);

    [Fact]
    public void Intel_without_ring0_hides_cpu_temperature_instead_of_showing_zero()
    {
        SensorCatalog catalog = IntelLaptop(withRing0: false).Build(ring0Available: false);

        MetricSelection temp = Pick(catalog, MetricKind.CpuTemperature, IntelCpuId);

        Assert.Null(temp.Pick);
        Assert.Contains("no reading", temp.Reason);
    }

    [Fact]
    public void Intel_without_ring0_treats_zero_package_power_as_missing()
    {
        SensorCatalog catalog = IntelLaptop(withRing0: false).Build(ring0Available: false);

        MetricSelection power = Pick(catalog, MetricKind.CpuPower, IntelCpuId);

        Assert.Null(power.Pick);
        Assert.Contains("PawnIO", power.Reason);
    }

    [Fact]
    public void Intel_without_ring0_still_shows_load_from_windows_counters()
    {
        SensorCatalog catalog = IntelLaptop(withRing0: false).Build(ring0Available: false);

        Assert.Equal(41.11f, Value(catalog, Pick(catalog, MetricKind.CpuLoad, IntelCpuId)));
    }

    [Fact]
    public void Intel_with_ring0_prefers_package_temperature()
    {
        SensorCatalog catalog = IntelLaptop(withRing0: true).Build(ring0Available: true);

        MetricSelection temp = Pick(catalog, MetricKind.CpuTemperature, IntelCpuId);

        Assert.Equal(new SensorId(IntelCpuId, SensorKind.Temperature, "CPU Package"), Assert.Single(temp.Pick!.Sources));
        Assert.Equal(86, Value(catalog, temp));
    }

    [Fact]
    public void Hottest_core_uses_core_max()
    {
        SensorCatalog catalog = IntelLaptop(withRing0: true).Build(ring0Available: true);

        Assert.Equal(88, Value(catalog, Pick(catalog, MetricKind.CpuHottestCore, IntelCpuId)));
    }

    [Fact]
    public void Missing_package_and_core_max_fall_back_to_max_of_cores_without_tjmax_distance()
    {
        CatalogFixture f = new CatalogFixture().Hardware(IntelCpuId, "cpu", HardwareKind.Cpu)
            .Sensor(SensorKind.Temperature, "CPU Package", null)
            .Sensor(SensorKind.Temperature, "CPU Core #1", 61)
            .Sensor(SensorKind.Temperature, "CPU Core #2", 74)
            .Sensor(SensorKind.Temperature, "CPU Core #2 Distance to TjMax", 26);
        SensorCatalog catalog = f.Build(ring0Available: true);

        MetricSelection temp = Pick(catalog, MetricKind.CpuTemperature, IntelCpuId);

        Assert.Equal(Aggregation.Max, temp.Pick!.Aggregation);
        Assert.Equal(2, temp.Pick.Sources.Count);
        Assert.Equal(74, Value(catalog, temp));
        Assert.Contains("'CPU Package': no reading", temp.Reason);
    }

    [Fact]
    public void Clock_max_aggregates_all_cores()
    {
        SensorCatalog catalog = IntelLaptop(withRing0: true).Build(ring0Available: true);

        MetricSelection max = Pick(catalog, MetricKind.CpuClockMax, IntelCpuId);
        MetricSelection avg = Pick(catalog, MetricKind.CpuClock, IntelCpuId);

        Assert.Equal(8, max.Pick!.Sources.Count);
        Assert.Equal(3600, Value(catalog, max));
        Assert.Equal(3250, Value(catalog, avg));
    }

    [Fact]
    public void Zero_power_is_trusted_when_ring0_is_available()
    {
        CatalogFixture f = new CatalogFixture().Hardware(IntelCpuId, "cpu", HardwareKind.Cpu)
            .Sensor(SensorKind.Power, "CPU Package", 0);

        Assert.NotNull(Pick(f.Build(ring0Available: true), MetricKind.CpuPower, IntelCpuId).Pick);
    }

    [Fact]
    public void Amd_prefers_tctl_tdie_over_offset_tctl()
    {
        SensorCatalog catalog = AmdDesktop().Build(ring0Available: true);

        MetricSelection temp = Pick(catalog, MetricKind.CpuTemperature, AmdCpuId);

        Assert.Equal("Core (Tctl/Tdie)", Assert.Single(temp.Pick!.Sources).Name);
    }

    [Fact]
    public void Amd_uses_package_power_and_svi2_voltage()
    {
        SensorCatalog catalog = AmdDesktop().Build(ring0Available: true);

        Assert.Equal(105.5f, Value(catalog, Pick(catalog, MetricKind.CpuPower, AmdCpuId)));
        Assert.Equal("Core (SVI2 TFN)", Pick(catalog, MetricKind.CpuVoltage, AmdCpuId).Pick!.Sources[0].Name);
    }

    [Fact]
    public void Amd_with_only_ccd_temperatures_uses_hottest_ccd()
    {
        CatalogFixture f = new CatalogFixture().Hardware(AmdCpuId, "Ryzen 9", HardwareKind.Cpu)
            .Sensor(SensorKind.Temperature, "CCD1 (Tdie)", 66)
            .Sensor(SensorKind.Temperature, "CCD2 (Tdie)", 71);
        SensorCatalog catalog = f.Build(ring0Available: true);

        Assert.Equal(71, Value(catalog, Pick(catalog, MetricKind.CpuTemperature, AmdCpuId)));
    }

    [Fact]
    public void Cpu_fan_comes_from_super_io_labelled_cpu_and_never_a_guessed_header()
    {
        SensorCatalog catalog = AmdDesktop().Build(ring0Available: true);

        MetricSelection fan = Pick(catalog, MetricKind.CpuFan, AmdCpuId);

        Assert.Equal(1250, Value(catalog, fan));
        Assert.Contains("Nuvoton", fan.Reason);
    }

    [Fact]
    public void Cpu_fan_is_hidden_when_only_unlabelled_headers_exist()
    {
        CatalogFixture f = new CatalogFixture().Hardware(AmdCpuId, "cpu", HardwareKind.Cpu)
            .Hardware("/lpc/it8686e", "ITE IT8686E", HardwareKind.SuperIO)
            .Sensor(SensorKind.Fan, "Fan #1", 900);

        Assert.Null(Pick(f.Build(ring0Available: true), MetricKind.CpuFan, AmdCpuId).Pick);
    }

    [Fact]
    public void Nvidia_gpu_picks_core_and_hotspot_temperatures()
    {
        SensorCatalog catalog = IntelLaptop(withRing0: false).Build(ring0Available: false);

        Assert.Equal(76, Value(catalog, Pick(catalog, MetricKind.GpuTemperature, NvidiaId)));
        Assert.Equal(79.156f, Value(catalog, Pick(catalog, MetricKind.GpuHotspot, NvidiaId)));
        Assert.Equal(33, Value(catalog, Pick(catalog, MetricKind.GpuLoad, NvidiaId)));
        Assert.Equal(1519, Value(catalog, Pick(catalog, MetricKind.GpuMemoryUsed, NvidiaId)));
    }

    [Fact]
    public void Integrated_gpu_falls_back_to_d3d_load_and_hides_zero_power()
    {
        SensorCatalog catalog = IntelLaptop(withRing0: false).Build(ring0Available: false);

        MetricSelection load = Pick(catalog, MetricKind.GpuLoad, IntelGpuId);
        Assert.Equal("D3D 3D", load.Pick!.Sources[0].Name);
        Assert.Contains("rule 2/2", load.Reason);
        Assert.Null(Pick(catalog, MetricKind.GpuPower, IntelGpuId).Pick);
        Assert.Null(Pick(catalog, MetricKind.GpuTemperature, IntelGpuId).Pick);
    }

    [Fact]
    public void Override_beats_rules()
    {
        SensorCatalog catalog = IntelLaptop(withRing0: true).Build(ring0Available: true);
        var wanted = new SensorId(IntelCpuId, SensorKind.Temperature, "Core Average");
        var overrides = new Dictionary<string, SensorId> { [SensorSelector.OverrideKey(MetricKind.CpuTemperature, IntelCpuId)] = wanted };

        MetricSelection temp = Pick(catalog, MetricKind.CpuTemperature, IntelCpuId, overrides);

        Assert.True(temp.IsOverride);
        Assert.Equal(75, Value(catalog, temp));
    }

    [Fact]
    public void Override_for_vanished_sensor_falls_back_to_rules_and_says_so()
    {
        SensorCatalog catalog = IntelLaptop(withRing0: true).Build(ring0Available: true);
        var gone = new SensorId("/intelcpu/1", SensorKind.Temperature, "CPU Package");
        var overrides = new Dictionary<string, SensorId> { [SensorSelector.OverrideKey(MetricKind.CpuTemperature, IntelCpuId)] = gone };

        MetricSelection temp = Pick(catalog, MetricKind.CpuTemperature, IntelCpuId, overrides);

        Assert.False(temp.IsOverride);
        Assert.StartsWith("override 'CPU Package' not found", temp.Reason);
        Assert.Equal(86, Value(catalog, temp));
    }

    [Fact]
    public void Devices_exclude_virtual_memory_and_filter_driver_nics()
    {
        SensorCatalog catalog = IntelLaptop(withRing0: false).Build(ring0Available: false);

        var names = SensorSelector.Devices(catalog).Select(d => d.Name).ToList();

        Assert.Contains("Wi-Fi", names);
        Assert.DoesNotContain("Wi-Fi-QoS Packet Scheduler-0000", names);
        Assert.DoesNotContain("Virtual Memory", names);
    }

    [Fact]
    public void Ram_comes_from_physical_memory_not_commit_charge()
    {
        SensorCatalog catalog = IntelLaptop(withRing0: false).Build(ring0Available: false);

        MetricSelection ram = SensorSelector.SelectAll(catalog).Single(s => s.Metric == MetricKind.RamLoad);

        Assert.Equal("/ram", ram.Device.Id);
        Assert.Equal(77.39f, Value(catalog, ram));
    }

    [Fact]
    public void Core_loads_average_smt_threads_per_core()
    {
        SensorCatalog catalog = IntelLaptop(withRing0: false).Build(ring0Available: false);

        IReadOnlyList<CoreLoad> cores = SensorSelector.SelectCoreLoads(catalog, IntelCpuId);

        Assert.Equal(8, cores.Count);
        Assert.Equal(1, cores[0].Core);
        Assert.Equal(12, cores[0].Pick.Combine(id => catalog.Find(id)?.Value)); // (10 + 14) / 2
        Assert.DoesNotContain(cores, c => c.Pick.Sources.Any(s => s.Name == "CPU Core Max"));
    }

    [Fact]
    public void Combine_ignores_sources_without_value_and_returns_null_when_none_have_one()
    {
        var a = new SensorId("/x", SensorKind.Temperature, "a");
        var b = new SensorId("/x", SensorKind.Temperature, "b");
        var pick = new SensorPick([a, b], Aggregation.Average);

        Assert.Equal(40, pick.Combine(id => id == a ? 40 : null));
        Assert.Null(pick.Combine(_ => null));
        Assert.Null(pick.Combine(_ => float.NaN));
    }
}
