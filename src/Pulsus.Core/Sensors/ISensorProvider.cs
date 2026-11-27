namespace Pulsus.Core.Sensors;

/// <summary>
/// Source of sensor readings. Every member is called from the polling thread only, so implementations
/// need no locking; LHM in particular is not safe to update from two threads at once.
/// </summary>
public interface ISensorProvider : IDisposable
{
    /// <summary>Opens hardware access and enumerates. Slow (seconds for LHM), never call it on the UI thread.</summary>
    SensorCatalog Open();

    /// <summary>Refreshes every reading. Must not throw for one broken device; providers isolate that themselves.</summary>
    void Update();

    /// <summary>Latest value from the last <see cref="Update"/>, or null when the sensor has none.</summary>
    float? Read(SensorId id);

    /// <summary>Windows "% Processor Performance" (above 100 while boosting), or null when unavailable.</summary>
    float? ProcessorPerformancePercent { get; }

    /// <summary>Rated base clock, the baseline for turbo detection; null when unknown.</summary>
    double? BaseClockMhz { get; }

    /// <summary>True for the --demo provider, so the UI can label invented numbers as such.</summary>
    bool IsDemo { get; }

    /// <summary>Why some readings are missing (driver, elevation), in one actionable sentence; null when nothing is.</summary>
    string? DegradedReason { get; }
}
