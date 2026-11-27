namespace Pulsus.Core.Metrics;

/// <param name="HardwareId">LHM network hardware id, e.g. "/nic/%7B8221BADD-...%7D".</param>
/// <param name="HasDefaultRoute">True when Windows has a gateway on this interface, i.e. it can reach the internet.</param>
/// <param name="BytesPerSecond">Upload plus download this tick; NaN when unknown.</param>
public readonly record struct AdapterSample(string HardwareId, bool HasDefaultRoute, float BytesPerSecond);

/// <summary>
/// Chooses the one network adapter the widget shows. A laptop lists a dozen interfaces (Wi-Fi, Bluetooth PAN,
/// Hyper-V switches, VPN tunnels); the interesting one is the up adapter with a default route that is moving
/// the most traffic. Switching needs a sustained lead so the tile doesn't jump between Wi-Fi and a VPN tunnel
/// that carries the same packets.
/// </summary>
public sealed class ActiveAdapterPicker
{
    /// <summary>Ticks another adapter must out-carry the current one before the tile switches to it.</summary>
    public const int SwitchTicks = 5;

    private string? _challenger;
    private int _challengerTicks;

    public string? Current { get; private set; }

    public string? Update(IReadOnlyList<AdapterSample> adapters)
    {
        string? best = null;
        float bestRate = float.NegativeInfinity;
        bool currentStillRoutable = false;
        float currentRate = 0;
        foreach (AdapterSample a in adapters)
        {
            if (!a.HasDefaultRoute) continue;
            float rate = float.IsFinite(a.BytesPerSecond) ? a.BytesPerSecond : 0;
            if (a.HardwareId == Current)
            {
                currentStillRoutable = true;
                currentRate = rate;
            }
            if (rate > bestRate)
            {
                best = a.HardwareId;
                bestRate = rate;
            }
        }

        // First pick, or the current adapter lost its route (unplugged, VPN dropped): switch at once.
        if (!currentStillRoutable)
        {
            Current = best;
            ResetChallenge();
            return Current;
        }

        if (best == Current || bestRate <= currentRate)
        {
            ResetChallenge();
            return Current;
        }

        _challengerTicks = best == _challenger ? _challengerTicks + 1 : 1;
        _challenger = best;
        if (_challengerTicks >= SwitchTicks)
        {
            Current = best;
            ResetChallenge();
        }
        return Current;
    }

    /// <summary>
    /// The Windows interface GUID inside an LHM network hardware id ("/nic/%7B...%7D" becomes "{...}"),
    /// which matches <c>NetworkInterface.Id</c>; names would not, since LHM and Windows disagree on some of them.
    /// </summary>
    public static string? InterfaceIdOf(string hardwareId)
    {
        const string prefix = "/nic/";
        if (!hardwareId.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)) return null;
        string id = Uri.UnescapeDataString(hardwareId[prefix.Length..]);
        return id.Length > 0 ? id : null;
    }

    /// <summary>Forget the current pick, e.g. when the set of tracked adapters is rebuilt.</summary>
    public void Reset()
    {
        Current = null;
        ResetChallenge();
    }

    private void ResetChallenge()
    {
        _challenger = null;
        _challengerTicks = 0;
    }
}
