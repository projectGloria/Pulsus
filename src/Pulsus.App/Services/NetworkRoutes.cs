using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Windows.Threading;
using Serilog;

namespace Pulsus.App.Services;

/// <summary>
/// Which network interfaces are up and have a default gateway, by Windows interface GUID. Recomputed only
/// when Windows reports an address change, because enumerating interfaces allocates and takes a few ms:
/// fine on a Wi-Fi reconnect, wasteful every second.
/// </summary>
public sealed class NetworkRoutes : IDisposable
{
    private readonly Dispatcher _dispatcher;
    private HashSet<string> _routable = new(StringComparer.OrdinalIgnoreCase);

    public NetworkRoutes(Dispatcher dispatcher)
    {
        _dispatcher = dispatcher;
        Refresh();
        NetworkChange.NetworkAddressChanged += OnAddressChanged;
    }

    /// <summary>Call on the UI thread only; the set is replaced, never mutated, so a reader never sees it half-built.</summary>
    public bool HasDefaultRoute(string interfaceId) => _routable.Contains(interfaceId);

    public void Dispose() => NetworkChange.NetworkAddressChanged -= OnAddressChanged;

    // Raised on a thread-pool thread, often several times in a burst during one reconnect.
    // The next poll tick picks up the new set; nothing else needs telling.
    private void OnAddressChanged(object? sender, EventArgs e) => _dispatcher.BeginInvoke(Refresh);

    private void Refresh()
    {
        var routable = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        try
        {
            foreach (NetworkInterface nic in NetworkInterface.GetAllNetworkInterfaces())
            {
                // Windows keeps the persistent route of a disconnected Wi-Fi adapter, so "Up" is checked too.
                if (nic.OperationalStatus != OperationalStatus.Up
                    || nic.NetworkInterfaceType == NetworkInterfaceType.Loopback)
                    continue;
                foreach (GatewayIPAddressInformation gw in nic.GetIPProperties().GatewayAddresses)
                {
                    if (gw.Address.AddressFamily is AddressFamily.InterNetwork or AddressFamily.InterNetworkV6
                        && !gw.Address.Equals(System.Net.IPAddress.Any)
                        && !gw.Address.Equals(System.Net.IPAddress.IPv6Any))
                    {
                        routable.Add(nic.Id);
                        break;
                    }
                }
            }
        }
        catch (NetworkInformationException ex)
        {
            Log.Warning(ex, "Listing network interfaces failed; keeping the previous set");
            return;
        }
        _routable = routable;
        Log.Information("Interfaces with a default route: {Ids}", routable);
    }
}
