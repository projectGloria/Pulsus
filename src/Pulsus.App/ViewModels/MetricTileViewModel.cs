using CommunityToolkit.Mvvm.ComponentModel;
using Pulsus.Core.Metrics;

namespace Pulsus.App.ViewModels;

/// <summary>One number on the widget, bound to one <see cref="MetricLayout"/> value slot.</summary>
public sealed partial class MetricTileViewModel : ObservableObject
{
    private readonly ValueFormat _format;
    private readonly Threshold? _threshold;
    private long _shownKey = long.MinValue;

    /// <param name="history">Shared with the main view model, which appends to it every tick; null when the tile has no sparkline.</param>
    /// <param name="sparkMax">Fixed top of the sparkline (100 for percentages), or NaN to scale to the data.</param>
    public MetricTileViewModel(string label, int slot, ValueFormat format, Threshold? threshold,
        RingBuffer<float>? history = null, double sparkMax = double.NaN)
    {
        Label = label;
        Slot = slot;
        _format = format;
        _threshold = threshold;
        History = history;
        SparkMax = sparkMax;
    }

    public string Label { get; }

    public int Slot { get; }

    public RingBuffer<float>? History { get; }

    public double SparkMax { get; }

    public bool HasSparkline => History is not null;

    [ObservableProperty]
    public partial string Text { get; private set; } = ValueFormat.Missing;

    [ObservableProperty]
    public partial ThresholdLevel Level { get; private set; }

    /// <summary>Bumped after <see cref="History"/> gained a sample, telling the sparkline to redraw.</summary>
    [ObservableProperty]
    public partial int HistoryVersion { get; private set; }

    /// <summary>
    /// Shows the reading exactly as measured. No easing between ticks: an animated value would display
    /// numbers the sensor never reported, which the spec rules out ("never fake sensor values").
    /// </summary>
    public void Update(float value)
    {
        Level = ThresholdEvaluator.Evaluate(value, _threshold);
        if (History is not null)
            HistoryVersion++;

        // Only build a new string when the visible digits change; most ticks they don't.
        long key = _format.Key(value);
        if (key == _shownKey)
            return;
        _shownKey = key;
        Text = _format.Format(value);
    }
}
