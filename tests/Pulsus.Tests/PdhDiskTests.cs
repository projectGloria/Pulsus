using Pulsus.Core.Metrics;
using Pulsus.Core.Sensors;

namespace Pulsus.Tests;

public class PdhDiskTests
{
    [Theory]
    [InlineData("0 C:", 0, new[] { "C:" })]
    [InlineData("1 D: E:", 1, new[] { "D:", "E:" })]
    [InlineData("2", 2, new string[0])]
    public void Parses_windows_physical_disk_instance_names(string name, int number, string[] volumes)
    {
        PhysicalDiskInstance? disk = PhysicalDiskInstance.Parse(name);

        Assert.NotNull(disk);
        Assert.Equal(number, disk.DiskNumber);
        Assert.Equal(volumes, disk.Volumes);
        Assert.Equal($"/pdh/physicaldisk/{number}", disk.HardwareId);
    }

    [Theory]
    [InlineData("_Total")]
    [InlineData("")]
    [InlineData("-1 C:")]
    public void Rejects_total_and_malformed_instances(string name) => Assert.Null(PhysicalDiskInstance.Parse(name));

    [Fact]
    public void Display_name_uses_model_and_letters_and_falls_back_to_disk_number()
    {
        PhysicalDiskInstance disk = PhysicalDiskInstance.Parse("0 C: D:")!;

        Assert.Equal("CT500P3PSSD8 (C:, D:)", disk.DisplayName("CT500P3PSSD8 "));
        Assert.Equal("Disk 0 (C:, D:)", disk.DisplayName(null));
    }

    [Fact]
    public void Selector_maps_pdh_disk_sensors_to_disk_metrics_and_hides_temperature()
    {
        PhysicalDiskInstance disk = PhysicalDiskInstance.Parse("0 C:")!;
        SensorCatalog catalog = new CatalogFixture()
            .Hardware(disk.HardwareId, disk.DisplayName("CT500P3PSSD8"), HardwareKind.Storage)
            .Sensor(SensorKind.Load, PhysicalDiskInstance.ActivitySensor, 0) // An idle disk really is 0 % busy.
            .Sensor(SensorKind.Throughput, PhysicalDiskInstance.ReadSensor, 1_048_576)
            .Sensor(SensorKind.Throughput, PhysicalDiskInstance.WriteSensor, 0)
            .Sensor(SensorKind.Load, PhysicalDiskInstance.UsedSpaceSensor, 61.5f)
            .Build(ring0Available: false);
        HardwareDescriptor device = Assert.Single(SensorSelector.Devices(catalog));

        float? Value(MetricKind metric) =>
            SensorSelector.Select(catalog, metric, device).Pick?.Combine(id => catalog.Find(id)?.Value);

        Assert.Equal(0f, Value(MetricKind.DiskActivity));
        Assert.Equal(1_048_576f, Value(MetricKind.DiskRead));
        Assert.Equal(0f, Value(MetricKind.DiskWrite));
        Assert.Equal(61.5f, Value(MetricKind.DiskUsedSpace));
        Assert.Null(SensorSelector.Select(catalog, MetricKind.DiskTemperature, device).Pick);
    }

    [Fact]
    public void Disk_without_drive_letters_has_no_used_space_tile()
    {
        PhysicalDiskInstance disk = PhysicalDiskInstance.Parse("1")!;
        SensorCatalog catalog = new CatalogFixture()
            .Hardware(disk.HardwareId, disk.DisplayName(null), HardwareKind.Storage)
            .Sensor(SensorKind.Load, PhysicalDiskInstance.ActivitySensor, 3)
            .Sensor(SensorKind.Load, PhysicalDiskInstance.UsedSpaceSensor, null)
            .Build(ring0Available: false);

        MetricSelection used = SensorSelector.Select(catalog, MetricKind.DiskUsedSpace, catalog.Hardware[0]);

        Assert.Null(used.Pick);
        Assert.Contains("no reading", used.Reason);
    }
}
