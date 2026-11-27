using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;

namespace Pulsus.Core.Settings;

/// <summary>Upgrades the raw JSON of one version to the next. Works on JSON, not on the C# type, because the old shape no longer exists as a type.</summary>
public interface ISettingsMigration
{
    int FromVersion { get; }
    void Apply(JsonObject settings);
}

public enum SettingsLoadOutcome { Missing, Loaded, Migrated, Corrupt, NewerVersion }

public sealed record SettingsLoadResult(PulsusSettings Settings, SettingsLoadOutcome Outcome, string? Detail = null);

public sealed class SettingsStore
{
    /// <summary>Migrations shipped with the app, one per version bump. Empty while v1 is the only format.</summary>
    public static IReadOnlyList<ISettingsMigration> BuiltInMigrations { get; } = [];

    public static JsonSerializerOptions JsonOptions { get; } = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        Converters = { new JsonStringEnumConverter() },
    };

    private readonly string _path;
    private readonly IReadOnlyList<ISettingsMigration> _migrations;
    private readonly int _targetVersion;

    public SettingsStore(string path) : this(path, BuiltInMigrations, PulsusSettings.CurrentVersion) { }

    /// <summary>Lets tests supply their own migration chain and target version.</summary>
    public SettingsStore(string path, IReadOnlyList<ISettingsMigration> migrations, int targetVersion)
    {
        _path = path;
        _migrations = migrations;
        _targetVersion = targetVersion;
    }

    public string BackupPath => _path + ".bad";

    public SettingsLoadResult Load()
    {
        if (!File.Exists(_path))
            return Fresh(SettingsLoadOutcome.Missing);

        string? detail;
        try
        {
            if (JsonNode.Parse(File.ReadAllText(_path)) is not JsonObject root)
                throw new JsonException("root is not an object");

            int version = root["version"]?.GetValue<int>() ?? 0;
            SettingsLoadOutcome outcome = SettingsLoadOutcome.Loaded;
            detail = null;

            if (version > _targetVersion)
            {
                // Written by a newer Pulsus (user downgraded). Read what we understand, ignore the rest,
                // and don't save over it until something changes, so upgrading again loses nothing.
                outcome = SettingsLoadOutcome.NewerVersion;
                detail = $"file is v{version}, this build understands v{_targetVersion}";
            }
            else if (version < _targetVersion)
            {
                Migrate(root, version);
                outcome = SettingsLoadOutcome.Migrated;
                detail = $"migrated v{version} -> v{_targetVersion}";
            }

            PulsusSettings settings = root.Deserialize<PulsusSettings>(JsonOptions)
                ?? throw new JsonException("deserialized to null");
            settings.Normalize();
            if (outcome == SettingsLoadOutcome.Migrated)
                Save(settings);
            return new SettingsLoadResult(settings, outcome, detail);
        }
        catch (Exception ex) when (ex is JsonException or InvalidOperationException or FormatException or InvalidDataException)
        {
            detail = ex.Message;
        }

        // Keep the broken file for the user to inspect, but never block startup on it.
        File.Copy(_path, BackupPath, overwrite: true);
        File.Delete(_path);
        return Fresh(SettingsLoadOutcome.Corrupt, $"{detail}; backed up to {Path.GetFileName(BackupPath)}");
    }

    public void Save(PulsusSettings settings)
    {
        // Stamp our own version: what we write is our shape, even if the file we loaded came from a newer build.
        settings.Version = _targetVersion;
        Directory.CreateDirectory(Path.GetDirectoryName(_path)!);
        // Write-then-rename: a crash or power cut mid-write leaves the old file intact, not a truncated one.
        string temp = _path + ".tmp";
        File.WriteAllText(temp, JsonSerializer.Serialize(settings, JsonOptions));
        File.Move(temp, _path, overwrite: true);
    }

    private void Migrate(JsonObject root, int fromVersion)
    {
        for (int v = fromVersion; v < _targetVersion; v++)
        {
            ISettingsMigration step = _migrations.FirstOrDefault(m => m.FromVersion == v)
                ?? throw new InvalidDataException($"no migration from settings v{v}");
            step.Apply(root);
        }
        root["version"] = _targetVersion;
    }

    private static SettingsLoadResult Fresh(SettingsLoadOutcome outcome, string? detail = null) =>
        new(new PulsusSettings(), outcome, detail);
}
