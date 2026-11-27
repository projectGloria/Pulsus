using System.Text.RegularExpressions;

namespace Pulsus.Core.Sensors;

/// <summary>
/// Windows exposes every NDIS filter bound to an adapter as its own interface, named
/// "&lt;adapter&gt;-&lt;filter name&gt;-0000" (e.g. "Wi-Fi-QoS Packet Scheduler-0000"). They mirror the
/// real adapter's counters, so showing them would list the same traffic four or five times.
/// </summary>
public static partial class NetworkAdapterFilter
{
    public static bool IsFilterDriverBinding(string adapterName) => FilterSuffix().IsMatch(adapterName);

    [GeneratedRegex(@"-[^-].*-\d{4}$", RegexOptions.CultureInvariant)]
    private static partial Regex FilterSuffix();
}
