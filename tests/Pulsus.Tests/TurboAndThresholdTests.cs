using Pulsus.Core.Metrics;

namespace Pulsus.Tests;

public class TurboHeuristicTests
{
    [Theory]
    [InlineData(4600.0, 2300.0, null, TurboState.On)]
    [InlineData(2340.0, 2300.0, null, TurboState.Off)]   // within the 2 % jitter margin
    [InlineData(2347.0, 2300.0, null, TurboState.On)]   // just past it
    [InlineData(null, null, 121.0, TurboState.On)]      // no ring0: PDH alone decides
    [InlineData(null, null, 97.5, TurboState.Off)]
    [InlineData(null, 2300.0, null, TurboState.Unknown)]
    [InlineData(null, null, null, TurboState.Unknown)]
    [InlineData(2000.0, 2300.0, 112.0, TurboState.On)]  // either signal is enough
    [InlineData(0.0, 2300.0, null, TurboState.Unknown)] // a 0 MHz clock is a missing reading
    public void Evaluate(double? clock, double? baseClock, double? perf, TurboState expected) =>
        Assert.Equal(expected, TurboHeuristic.Evaluate(clock, baseClock, perf));

    [Fact]
    public void First_verdict_applies_immediately()
    {
        var turbo = new TurboHeuristic();

        Assert.Equal(TurboState.On, turbo.Update(null, null, 120));
    }

    [Fact]
    public void Needs_two_consecutive_ticks_to_flip()
    {
        var turbo = new TurboHeuristic();
        turbo.Update(null, null, 120);

        Assert.Equal(TurboState.On, turbo.Update(null, null, 90));
        Assert.Equal(TurboState.Off, turbo.Update(null, null, 90));
    }

    [Fact]
    public void Alternating_readings_do_not_flicker()
    {
        var turbo = new TurboHeuristic();
        turbo.Update(null, null, 120);

        for (int i = 0; i < 6; i++)
            Assert.Equal(TurboState.On, turbo.Update(null, null, i % 2 == 0 ? 90 : 120));
    }

    [Fact]
    public void Losing_inputs_reports_unknown_at_once()
    {
        var turbo = new TurboHeuristic();
        turbo.Update(null, null, 120);

        Assert.Equal(TurboState.Unknown, turbo.Update(null, null, null));
    }
}

public class ThresholdEvaluatorTests
{
    [Theory]
    [InlineData(70f, ThresholdLevel.Normal)]
    [InlineData(80f, ThresholdLevel.Warning)]
    [InlineData(94.9f, ThresholdLevel.Warning)]
    [InlineData(95f, ThresholdLevel.Critical)]
    public void Higher_is_worse(float value, ThresholdLevel expected) =>
        Assert.Equal(expected, ThresholdEvaluator.Evaluate(value, new Threshold(80, 95)));

    [Theory]
    [InlineData(50f, ThresholdLevel.Normal)]
    [InlineData(20f, ThresholdLevel.Warning)]
    [InlineData(10f, ThresholdLevel.Critical)]
    public void Lower_is_worse_for_battery(float value, ThresholdLevel expected) =>
        Assert.Equal(expected, ThresholdEvaluator.Evaluate(value, ThresholdEvaluator.Defaults[MetricKind.BatteryCharge]));

    [Fact]
    public void No_threshold_or_nan_is_normal()
    {
        Assert.Equal(ThresholdLevel.Normal, ThresholdEvaluator.Evaluate(500, null));
        Assert.Equal(ThresholdLevel.Normal, ThresholdEvaluator.Evaluate(float.NaN, new Threshold(1, 2)));
    }

    [Fact]
    public void Valid_user_threshold_wins_and_inverted_one_falls_back()
    {
        var good = new Dictionary<MetricKind, Threshold> { [MetricKind.CpuTemperature] = new(70, 85) };
        var inverted = new Dictionary<MetricKind, Threshold> { [MetricKind.CpuTemperature] = new(95, 80) };

        Assert.Equal(70, ThresholdEvaluator.Resolve(MetricKind.CpuTemperature, good)!.Warning);
        Assert.Equal(ThresholdEvaluator.Defaults[MetricKind.CpuTemperature], ThresholdEvaluator.Resolve(MetricKind.CpuTemperature, inverted));
    }
}
