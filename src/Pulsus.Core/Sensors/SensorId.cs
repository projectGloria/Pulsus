namespace Pulsus.Core.Sensors;

/// <summary>
/// Stable identity of a sensor across restarts. LHM's own sensor identifier embeds an index that
/// shifts when firmware or driver versions add sensors, so we key on hardware + type + name instead:
/// that is what a user's override in settings.json has to survive.
/// </summary>
public readonly record struct SensorId(string HardwareId, SensorKind Kind, string Name)
{
    private const char Separator = '|';

    public override string ToString() => $"{HardwareId}{Separator}{Kind}{Separator}{Name}";

    public static bool TryParse(string? text, out SensorId id)
    {
        id = default;
        if (string.IsNullOrEmpty(text)) return false;

        // Hardware ids never contain '|', but sensor names might, so split on the first two only.
        int first = text.IndexOf(Separator);
        if (first <= 0) return false;
        int second = text.IndexOf(Separator, first + 1);
        if (second < 0 || second == text.Length - 1) return false;

        if (!Enum.TryParse(text.AsSpan(first + 1, second - first - 1), out SensorKind kind)) return false;
        id = new SensorId(text[..first], kind, text[(second + 1)..]);
        return true;
    }
}
