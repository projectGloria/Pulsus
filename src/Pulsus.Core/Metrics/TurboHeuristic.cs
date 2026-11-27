namespace Pulsus.Core.Metrics;

public enum TurboState { Unknown, Off, On }

/// <summary>
/// Windows has no "turbo is active" flag, so this infers it from two independent signals:
/// <list type="bullet">
/// <item>the busiest core's clock above the rated base clock (WMI Win32_Processor.MaxClockSpeed), and</item>
/// <item>PDH "% Processor Performance" above 100, which Windows reports when cores run past nominal frequency.</item>
/// </list>
/// Either one is enough. The PDH counter works without the PawnIO driver, which is why it is worth having
/// when LHM's clock sensors are blank.
/// </summary>
public sealed class TurboHeuristic
{
    /// <summary>2 % margin: base-clock readings jitter a few MHz around nominal (BCLK spread, rounding).</summary>
    public const double ClockMargin = 1.02;

    /// <summary>Ticks a new On/Off verdict must persist before the badge flips, so a single boosted tick doesn't flicker it.</summary>
    public const int RequiredTicks = 2;

    private TurboState _pending = TurboState.Unknown;
    private int _pendingTicks;

    public TurboState State { get; private set; } = TurboState.Unknown;

    /// <param name="maxCoreClockMhz">Highest per-core clock this tick, or null when unavailable.</param>
    /// <param name="baseClockMhz">Rated base clock, or null when WMI didn't provide it.</param>
    /// <param name="processorPerformancePercent">PDH "% Processor Performance" (_Total), or null.</param>
    public TurboState Update(double? maxCoreClockMhz, double? baseClockMhz, double? processorPerformancePercent)
    {
        TurboState raw = Evaluate(maxCoreClockMhz, baseClockMhz, processorPerformancePercent);

        // Losing the inputs means we no longer know: say so at once instead of holding a stale verdict.
        // Coming from Unknown, take the first real verdict at once too: hysteresis is for flicker, not for startup.
        if (raw == TurboState.Unknown || State == TurboState.Unknown)
        {
            State = raw;
            _pending = raw;
            _pendingTicks = 0;
            return State;
        }

        if (raw == State)
        {
            _pendingTicks = 0;
            return State;
        }

        _pendingTicks = raw == _pending ? _pendingTicks + 1 : 1;
        _pending = raw;
        if (_pendingTicks >= RequiredTicks)
        {
            State = raw;
            _pendingTicks = 0;
        }
        return State;
    }

    public static TurboState Evaluate(double? maxCoreClockMhz, double? baseClockMhz, double? processorPerformancePercent)
    {
        bool clockKnown = maxCoreClockMhz is > 0 && baseClockMhz is > 0;
        bool perfKnown = processorPerformancePercent is >= 0;
        if (!clockKnown && !perfKnown) return TurboState.Unknown;

        if (clockKnown && maxCoreClockMhz!.Value > baseClockMhz!.Value * ClockMargin) return TurboState.On;
        if (perfKnown && processorPerformancePercent!.Value > 100) return TurboState.On;
        return TurboState.Off;
    }
}
