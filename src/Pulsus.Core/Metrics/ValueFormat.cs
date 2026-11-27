using System.Globalization;

namespace Pulsus.Core.Metrics;

/// <summary>
/// How a tile turns a reading into text. <see cref="Key"/> identifies what would be displayed, so the UI can
/// skip building a new string when the visible digits did not change (most ticks, for most tiles).
/// </summary>
public abstract class ValueFormat
{
    public const string Missing = "–";

    /// <summary>Equal keys mean equal text. <see cref="long.MinValue"/> is reserved for "no reading".</summary>
    public abstract long Key(float value);

    public abstract string Format(float value);

    public static ValueFormat Degrees { get; } = new Fixed(1, 0, "°");
    public static ValueFormat Percent { get; } = new Fixed(1, 0, "%");
    public static ValueFormat Megahertz { get; } = new Fixed(1, 0, " MHz");
    public static ValueFormat Watts { get; } = new Fixed(1, 1, " W");
    /// <summary>Battery rate: LHM reports charging as positive and discharging as negative.</summary>
    public static ValueFormat SignedWatts { get; } = new Fixed(1, 1, " W", showPlus: true);
    public static ValueFormat Volts { get; } = new Fixed(1, 2, " V");
    public static ValueFormat Rpm { get; } = new Fixed(1, 0, " rpm");
    /// <summary>LHM reports RAM "Data" sensors in GB.</summary>
    public static ValueFormat Gigabytes { get; } = new Fixed(1, 1, " GB");
    /// <summary>LHM reports GPU memory "SmallData" sensors in MB.</summary>
    public static ValueFormat MegabytesAsGigabytes { get; } = new Fixed(1 / 1024f, 1, " GB");
    public static ValueFormat BytesPerSecond { get; } = new Rate();

    /// <summary>value × scale, rounded to a fixed number of decimals, then a unit.</summary>
    public sealed class Fixed(float scale, int decimals, string unit, bool showPlus = false) : ValueFormat
    {
        private readonly float _factor = MathF.Pow(10, decimals);
        private readonly string _numberFormat = "F" + decimals.ToString(CultureInfo.InvariantCulture);

        public override long Key(float value) =>
            float.IsFinite(value) ? (long)MathF.Round(value * scale * _factor) : long.MinValue;

        public override string Format(float value)
        {
            if (!float.IsFinite(value)) return Missing;
            // Format the rounded number so "-0.0" can't appear and the text always agrees with Key.
            long key = Key(value);
            string number = (key / _factor).ToString(_numberFormat, CultureInfo.CurrentCulture);
            return (showPlus && key > 0 ? "+" + number : number) + unit;
        }
    }

    /// <summary>Byte rates with a unit that fits the size: 820 B/s, 12.4 KB/s, 3.1 MB/s.</summary>
    public sealed class Rate : ValueFormat
    {
        private static readonly string[] Units = [" B/s", " KB/s", " MB/s", " GB/s"];

        public override long Key(float value)
        {
            if (!float.IsFinite(value)) return long.MinValue;
            (int unit, float scaled, int decimals) = Scale(value);
            return unit * 100_000_000L + (long)MathF.Round(scaled * MathF.Pow(10, decimals));
        }

        public override string Format(float value)
        {
            if (!float.IsFinite(value)) return Missing;
            (int unit, float scaled, int decimals) = Scale(value);
            return scaled.ToString(decimals == 0 ? "F0" : "F1", CultureInfo.CurrentCulture) + Units[unit];
        }

        private static (int Unit, float Scaled, int Decimals) Scale(float value)
        {
            float v = Math.Max(0, value);
            int unit = 0;
            // Switch units at 1000 rather than 1024 so the number never shows four digits.
            while (v >= 1000 && unit < Units.Length - 1)
            {
                v /= 1024;
                unit++;
            }
            int decimals = unit == 0 || v >= 100 ? 0 : 1;
            return (unit, v, decimals);
        }
    }

    /// <summary>"3d 4h" past a day, "5h 12m" otherwise; minutes are the finest step, so the text changes once a minute.</summary>
    public static string Uptime(TimeSpan uptime)
    {
        if (uptime < TimeSpan.Zero) uptime = TimeSpan.Zero;
        return uptime.TotalDays >= 1
            ? $"{(int)uptime.TotalDays}d {uptime.Hours}h"
            : $"{uptime.Hours}h {uptime.Minutes}m";
    }
}
