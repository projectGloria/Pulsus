using Pulsus.Core.Metrics;

namespace Pulsus.Core.Settings;

public enum WidgetLayout { Compact, Standard, Detailed }

public enum ThemeMode { System, Light, Dark }

public sealed record WindowPlacement(double Left, double Top);

public sealed class AlertSettings
{
    public bool Enabled { get; set; } = true;

    /// <summary>A reading must stay critical this long before a toast, so a compile spike doesn't page you.</summary>
    public int SustainSeconds { get; set; } = 10;

    public int CooldownMinutes { get; set; } = 5;
}

/// <summary>
/// Everything persisted in %APPDATA%\Pulsus\settings.json. Bump <see cref="CurrentVersion"/> and add an
/// <see cref="ISettingsMigration"/> whenever a property is renamed or changes meaning; additions need neither.
/// </summary>
public sealed class PulsusSettings
{
    public const int CurrentVersion = 1;
    public const int MinPollIntervalMs = 500;
    public const int MaxPollIntervalMs = 5000;

    public int Version { get; set; } = CurrentVersion;
    public int PollIntervalMs { get; set; } = 1000;
    public WidgetLayout Layout { get; set; } = WidgetLayout.Standard;
    public ThemeMode Theme { get; set; } = ThemeMode.System;
    public bool AlwaysOnTop { get; set; } = true;
    public bool ClickThrough { get; set; }
    public bool StartWithWindows { get; set; }
    public string Hotkey { get; set; } = "Ctrl+Alt+P";

    /// <summary>Hardware id of the GPU shown in compact layout; null picks the discrete GPU automatically.</summary>
    public string? PinnedGpuId { get; set; }

    /// <summary>Set after the first-run "restart as administrator" prompt, so it is only offered once.</summary>
    public bool ElevationPromptShown { get; set; }

    /// <summary>Key: <see cref="SensorSelector.OverrideKey"/>; value: <see cref="Sensors.SensorId"/> text.</summary>
    public Dictionary<string, string> SensorOverrides { get; set; } = [];

    public Dictionary<MetricKind, Threshold> Thresholds { get; set; } = [];

    /// <summary>Key: monitor device name (\\.\DISPLAY1), so each monitor layout remembers its own spot.</summary>
    public Dictionary<string, WindowPlacement> WindowPlacements { get; set; } = [];

    public AlertSettings Alerts { get; set; } = new();

    /// <summary>Overrides as typed ids. Unparseable entries (hand edits, old formats) are reported, not fatal.</summary>
    public Dictionary<string, Sensors.SensorId> ParseSensorOverrides(out List<string> invalidKeys)
    {
        var result = new Dictionary<string, Sensors.SensorId>();
        invalidKeys = [];
        foreach ((string key, string value) in SensorOverrides)
        {
            if (Sensors.SensorId.TryParse(value, out Sensors.SensorId id))
                result[key] = id;
            else
                invalidKeys.Add(key);
        }
        return result;
    }

    /// <summary>Repairs values a hand-edited file could break, instead of rejecting the whole file.</summary>
    public void Normalize()
    {
        PollIntervalMs = Math.Clamp(PollIntervalMs, MinPollIntervalMs, MaxPollIntervalMs);
        if (!Enum.IsDefined(Layout)) Layout = WidgetLayout.Standard;
        if (!Enum.IsDefined(Theme)) Theme = ThemeMode.System;
        if (string.IsNullOrWhiteSpace(Hotkey)) Hotkey = "Ctrl+Alt+P";
        SensorOverrides ??= [];
        Thresholds ??= [];
        WindowPlacements ??= [];
        Alerts ??= new AlertSettings();
        Alerts.SustainSeconds = Math.Clamp(Alerts.SustainSeconds, 0, 3600);
        Alerts.CooldownMinutes = Math.Clamp(Alerts.CooldownMinutes, 0, 1440);
    }
}
