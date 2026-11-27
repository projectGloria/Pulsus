using System.Text.Json.Nodes;
using Pulsus.Core.Metrics;
using Pulsus.Core.Settings;

namespace Pulsus.Tests;

public sealed class SettingsStoreTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "pulsus-tests-" + Guid.NewGuid().ToString("N"));
    private string SettingsPath => Path.Combine(_dir, "settings.json");

    public SettingsStoreTests() => Directory.CreateDirectory(_dir);

    public void Dispose() => Directory.Delete(_dir, recursive: true);

    [Fact]
    public void Missing_file_gives_defaults()
    {
        SettingsLoadResult result = new SettingsStore(SettingsPath).Load();

        Assert.Equal(SettingsLoadOutcome.Missing, result.Outcome);
        Assert.Equal(1000, result.Settings.PollIntervalMs);
    }

    [Fact]
    public void Round_trips_everything()
    {
        var store = new SettingsStore(SettingsPath);
        var saved = new PulsusSettings
        {
            PollIntervalMs = 2000,
            Layout = WidgetLayout.Detailed,
            PinnedGpuId = "/gpu-nvidia/0",
            SensorOverrides = { ["CpuTemperature@/intelcpu/0"] = "/intelcpu/0|Temperature|Core Max" },
            Thresholds = { [MetricKind.GpuHotspot] = new Threshold(85, 100) },
            WindowPlacements = { [@"\\.\DISPLAY1"] = new WindowPlacement(100, 40) },
        };

        store.Save(saved);
        SettingsLoadResult loaded = store.Load();

        Assert.Equal(SettingsLoadOutcome.Loaded, loaded.Outcome);
        Assert.Equal(2000, loaded.Settings.PollIntervalMs);
        Assert.Equal(WidgetLayout.Detailed, loaded.Settings.Layout);
        Assert.Equal("/gpu-nvidia/0", loaded.Settings.PinnedGpuId);
        Assert.Equal("/intelcpu/0|Temperature|Core Max", loaded.Settings.SensorOverrides["CpuTemperature@/intelcpu/0"]);
        Assert.Equal(new Threshold(85, 100), loaded.Settings.Thresholds[MetricKind.GpuHotspot]);
        Assert.Equal(new WindowPlacement(100, 40), loaded.Settings.WindowPlacements[@"\\.\DISPLAY1"]);
        Assert.Contains("\"layout\": \"Detailed\"", File.ReadAllText(SettingsPath)); // readable by hand
    }

    [Theory]
    [InlineData("{ not json")]
    [InlineData("[1,2,3]")]
    [InlineData("{\"version\":1,\"pollIntervalMs\":\"fast\"}")]
    [InlineData("{\"version\":\"one\"}")]
    public void Corrupt_file_is_backed_up_and_defaults_are_used(string content)
    {
        File.WriteAllText(SettingsPath, content);
        var store = new SettingsStore(SettingsPath);

        SettingsLoadResult result = store.Load();

        Assert.Equal(SettingsLoadOutcome.Corrupt, result.Outcome);
        Assert.Equal(content, File.ReadAllText(store.BackupPath));
        Assert.False(File.Exists(SettingsPath));
        Assert.Equal(1000, result.Settings.PollIntervalMs);
    }

    [Fact]
    public void Out_of_range_values_are_repaired_not_rejected()
    {
        File.WriteAllText(SettingsPath, "{\"version\":1,\"pollIntervalMs\":50,\"layout\":\"Detailed\",\"hotkey\":\"\"}");

        PulsusSettings s = new SettingsStore(SettingsPath).Load().Settings;

        Assert.Equal(PulsusSettings.MinPollIntervalMs, s.PollIntervalMs);
        Assert.Equal(WidgetLayout.Detailed, s.Layout);
        Assert.Equal("Ctrl+Alt+P", s.Hotkey);
    }

    /// <summary>Stand-in for a future schema change: moves one property to a new name.</summary>
    private sealed class RenameMigration(int from, string oldName, string newName) : ISettingsMigration
    {
        public int FromVersion => from;

        public void Apply(JsonObject settings)
        {
            if (settings.Remove(oldName, out JsonNode? value))
                settings[newName] = value;
        }
    }

    [Fact]
    public void Migrations_run_in_order_and_result_is_saved()
    {
        File.WriteAllText(SettingsPath, "{\"version\":1,\"interval\":2500}");
        ISettingsMigration[] chain =
        [
            new RenameMigration(2, "tempInterval", "pollIntervalMs"),
            new RenameMigration(1, "interval", "tempInterval"),
        ];

        SettingsLoadResult result = new SettingsStore(SettingsPath, chain, targetVersion: 3).Load();

        Assert.Equal(SettingsLoadOutcome.Migrated, result.Outcome);
        Assert.Equal(2500, result.Settings.PollIntervalMs);
        JsonObject onDisk = JsonNode.Parse(File.ReadAllText(SettingsPath))!.AsObject();
        Assert.Equal(3, onDisk["version"]!.GetValue<int>());
    }

    [Fact]
    public void Gap_in_migration_chain_is_treated_as_corrupt()
    {
        File.WriteAllText(SettingsPath, "{\"version\":1}");

        SettingsLoadResult result = new SettingsStore(SettingsPath, [], targetVersion: 2).Load();

        Assert.Equal(SettingsLoadOutcome.Corrupt, result.Outcome);
        Assert.Contains("no migration from settings v1", result.Detail);
    }

    [Fact]
    public void Newer_file_is_read_leniently_and_left_untouched()
    {
        string newer = "{\"version\":7,\"pollIntervalMs\":3000,\"someFutureThing\":true}";
        File.WriteAllText(SettingsPath, newer);

        SettingsLoadResult result = new SettingsStore(SettingsPath).Load();

        Assert.Equal(SettingsLoadOutcome.NewerVersion, result.Outcome);
        Assert.Equal(3000, result.Settings.PollIntervalMs);
        Assert.Equal(newer, File.ReadAllText(SettingsPath));
    }

    [Fact]
    public void Save_stamps_the_current_version()
    {
        var store = new SettingsStore(SettingsPath);

        store.Save(new PulsusSettings { Version = 7 });

        Assert.Equal(PulsusSettings.CurrentVersion, JsonNode.Parse(File.ReadAllText(SettingsPath))!["version"]!.GetValue<int>());
        Assert.False(File.Exists(SettingsPath + ".tmp"));
    }
}
