using Pulsus.Core.Metrics;

namespace Pulsus.App.Services;

/// <summary>Receives the poller's output. Every call arrives on the UI thread.</summary>
public interface IMetricSink
{
    /// <summary>Sensors are enumerated and selected; build tiles for <paramref name="layout"/>.</summary>
    void OnSensorsReady(MetricLayout layout, bool isDemo, string? degradedReason);

    /// <summary>New values. The snapshot is reused by the poller, so copy what you need and don't keep it.</summary>
    void OnSnapshot(MetricSnapshot snapshot);

    void OnSensorsFailed(string message);
}
