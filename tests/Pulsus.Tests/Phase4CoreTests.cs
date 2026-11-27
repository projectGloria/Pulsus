using System.Globalization;
using Pulsus.Core.Metrics;
using Pulsus.Core.Sensors;
using static Pulsus.Tests.CatalogFixture;

namespace Pulsus.Tests;

public class RingBufferTests
{
    [Fact]
    public void Keeps_the_newest_items_oldest_first_once_full()
    {
        var ring = new RingBuffer<int>(3);
        for (int i = 1; i <= 5; i++)
            ring.Add(i);

        Assert.Equal(3, ring.Count);
        Assert.Equal([3, 4, 5], new[] { ring[0], ring[1], ring[2] });
    }

    [Fact]
    public void Indexing_past_count_throws_and_clear_empties()
    {
        var ring = new RingBuffer<float>(4);
        ring.Add(1);
        Assert.Throws<ArgumentOutOfRangeException>(() => ring[1]);
        ring.Clear();
        Assert.Equal(0, ring.Count);
        ring.Add(9);
        Assert.Equal(9, ring[0]);
    }
}

public class ActiveAdapterPickerTests
{
    private const string Wifi = "/nic/%7BAAAA%7D";
    private const string Vpn = "/nic/%7BBBBB%7D";
    private const string HyperV = "/nic/%7BCCCC%7D";

    [Fact]
    public void Picks_the_busiest_adapter_with_a_default_route()
    {
        var picker = new ActiveAdapterPicker();
        string? pick = picker.Update([new(HyperV, false, 9_000_000), new(Wifi, true, 1000), new(Vpn, true, 10)]);
        Assert.Equal(Wifi, pick);
    }

    [Fact]
    public void Switches_only_after_a_sustained_lead()
    {
        var picker = new ActiveAdapterPicker();
        picker.Update([new(Wifi, true, 1000), new(Vpn, true, 10)]);
        for (int i = 1; i < ActiveAdapterPicker.SwitchTicks; i++)
            Assert.Equal(Wifi, picker.Update([new(Wifi, true, 10), new(Vpn, true, 5000)]));
        Assert.Equal(Vpn, picker.Update([new(Wifi, true, 10), new(Vpn, true, 5000)]));
    }

    [Fact]
    public void A_single_quiet_tick_resets_the_challenge()
    {
        var picker = new ActiveAdapterPicker();
        picker.Update([new(Wifi, true, 1000), new(Vpn, true, 10)]);
        for (int i = 1; i < ActiveAdapterPicker.SwitchTicks; i++)
            picker.Update([new(Wifi, true, 10), new(Vpn, true, 5000)]);
        picker.Update([new(Wifi, true, 5000), new(Vpn, true, 10)]);
        Assert.Equal(Wifi, picker.Update([new(Wifi, true, 10), new(Vpn, true, 5000)]));
    }

    [Fact]
    public void Losing_the_route_switches_at_once_and_no_candidate_gives_null()
    {
        var picker = new ActiveAdapterPicker();
        picker.Update([new(Wifi, true, 1000), new(Vpn, true, 10)]);
        Assert.Equal(Vpn, picker.Update([new(Wifi, false, 1000), new(Vpn, true, 10)]));
        Assert.Null(picker.Update([new(Wifi, false, 1000)]));
    }

    [Fact]
    public void Nan_rates_count_as_idle_rather_than_disqualifying()
    {
        var picker = new ActiveAdapterPicker();
        Assert.Equal(Wifi, picker.Update([new(Wifi, true, float.NaN)]));
    }

    [Theory]
    [InlineData("/nic/%7B8221BADD-0000-4000-8000-000000000001%7D", "{8221BADD-0000-4000-8000-000000000001}")]
    [InlineData("/intelcpu/0", null)]
    [InlineData("/nic/", null)]
    public void Extracts_the_interface_guid(string hardwareId, string? expected) =>
        Assert.Equal(expected, ActiveAdapterPicker.InterfaceIdOf(hardwareId));
}

public class ValueFormatTests
{
    // Formats use the current culture; pin it so the decimal separator is predictable.
    public ValueFormatTests() => CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;

    [Theory]
    [InlineData(64.4f, "64°")]
    [InlineData(64.6f, "65°")]
    [InlineData(float.NaN, "–")]
    public void Degrees(float value, string expected) => Assert.Equal(expected, ValueFormat.Degrees.Format(value));

    [Fact]
    public void Equal_keys_mean_equal_text()
    {
        Assert.Equal(ValueFormat.Percent.Key(41.2f), ValueFormat.Percent.Key(40.6f));
        Assert.NotEqual(ValueFormat.Percent.Key(41.6f), ValueFormat.Percent.Key(41.2f));
        Assert.Equal(long.MinValue, ValueFormat.Percent.Key(float.NaN));
    }

    [Fact]
    public void Small_negatives_never_show_minus_zero() =>
        Assert.Equal("0.0 W", ValueFormat.Watts.Format(-0.01f));

    [Theory]
    [InlineData(12.34f, "+12.3 W")]
    [InlineData(-8.06f, "-8.1 W")]
    [InlineData(0.01f, "0.0 W")]
    public void Battery_rate_shows_its_direction(float value, string expected) =>
        Assert.Equal(expected, ValueFormat.SignedWatts.Format(value));

    [Fact]
    public void Uptime_switches_to_days_after_one_day()
    {
        Assert.Equal("5h 12m", ValueFormat.Uptime(new TimeSpan(5, 12, 59)));
        Assert.Equal("3d 4h", ValueFormat.Uptime(new TimeSpan(3, 4, 30, 0)));
    }

    [Fact]
    public void Gpu_memory_megabytes_show_as_gigabytes() =>
        Assert.Equal("6.0 GB", ValueFormat.MegabytesAsGigabytes.Format(6144));

    [Theory]
    [InlineData(820f, "820 B/s")]
    [InlineData(999f, "999 B/s")]
    [InlineData(1000f, "1.0 KB/s")]
    [InlineData(12_700f, "12.4 KB/s")]
    [InlineData(150_000f, "146 KB/s")]
    [InlineData(3_250_000f, "3.1 MB/s")]
    [InlineData(-5f, "0 B/s")]
    public void Rates_pick_a_unit_that_keeps_three_digits(float value, string expected) =>
        Assert.Equal(expected, ValueFormat.BytesPerSecond.Format(value));

    [Fact]
    public void Rate_keys_differ_across_units_with_the_same_digits() =>
        Assert.NotEqual(ValueFormat.BytesPerSecond.Key(500f), ValueFormat.BytesPerSecond.Key(500f * 1024));
}

public class CoreLoadSlotTests
{
    [Fact]
    public void Core_loads_follow_the_metric_slots_and_average_threads()
    {
        SensorCatalog catalog = IntelLaptop(withRing0: false).Build(ring0Available: false);
        var layout = new MetricLayout(catalog, SensorSelector.SelectAll(catalog),
            SensorSelector.SelectCoreLoads(catalog, IntelCpuId));
        var provider = new FixedProvider(catalog);
        var sampler = new MetricSampler(provider, layout, (_, _) => { });
        MetricSnapshot snap = sampler.CreateSnapshot();

        sampler.Fill(snap, 1, DateTime.UnixEpoch);

        Assert.Equal(layout.Slots.Count + layout.CoreLoads.Count, snap.Values.Length);
        // Core #1 has threads at 10% and 14%.
        Assert.Equal(12f, snap.Values[layout.CoreLoadSlot(0)]);
    }

    private sealed class FixedProvider(SensorCatalog catalog) : ISensorProvider
    {
        public float? ProcessorPerformancePercent => null;
        public double? BaseClockMhz => null;
        public bool IsDemo => false;
        public string? DegradedReason => null;
        public SensorCatalog Open() => catalog;
        public void Update() { }
        public void Dispose() { }
        public float? Read(SensorId id) => catalog.Find(id)?.Value;
    }
}
