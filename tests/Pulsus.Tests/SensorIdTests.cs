using Pulsus.Core.Sensors;

namespace Pulsus.Tests;

public class SensorIdTests
{
    [Theory]
    [InlineData("/intelcpu/0", SensorKind.Temperature, "CPU Package")]
    [InlineData("/gpu-intel-integrated/%5C%5C%3F%5CPCI%23VEN_8086", SensorKind.SmallData, "D3D Shared Memory Used")]
    [InlineData("/battery/BIF0_9_1", SensorKind.Power, "Charge/Discharge Rate")]
    [InlineData("/x", SensorKind.Load, "name|with|pipes")]
    public void Round_trips_through_text(string hw, SensorKind kind, string name)
    {
        var id = new SensorId(hw, kind, name);

        Assert.True(SensorId.TryParse(id.ToString(), out SensorId parsed));
        Assert.Equal(id, parsed);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("/intelcpu/0")]
    [InlineData("/intelcpu/0|NotAKind|CPU Package")]
    [InlineData("|Temperature|CPU Package")]
    [InlineData("/intelcpu/0|Temperature|")]
    public void Rejects_malformed_text(string? text) => Assert.False(SensorId.TryParse(text, out _));

    [Theory]
    [InlineData("Wi-Fi-QoS Packet Scheduler-0000", true)]
    [InlineData("Wi-Fi-WFP Native MAC Layer LightWeight Filter-0000", true)]
    [InlineData("Local Area Connection* 9-WFP 802.3 MAC Layer LightWeight Filter-0000", true)]
    [InlineData("Ethernet 2-QoS Packet Scheduler-0000", true)]
    [InlineData("Wi-Fi", false)]
    [InlineData("Ethernet 2", false)]
    [InlineData("Ethernet (Kernel Debugger)", false)]
    [InlineData("Local Area Connection* 10", false)]
    [InlineData("Wintun", false)]
    public void Recognises_ndis_filter_bindings(string name, bool isFilter) =>
        Assert.Equal(isFilter, NetworkAdapterFilter.IsFilterDriverBinding(name));
}
