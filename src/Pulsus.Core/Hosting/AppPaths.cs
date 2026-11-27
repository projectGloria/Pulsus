namespace Pulsus.Core.Hosting;

/// <summary>Per-user data locations. Everything Pulsus writes lives under %APPDATA%\Pulsus so the installer's data_folders covers it.</summary>
public static class AppPaths
{
    public static string DataDirectory { get; } =
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Pulsus");

    public static string LogDirectory { get; } = Path.Combine(DataDirectory, "logs");

    public static string SettingsFile { get; } = Path.Combine(DataDirectory, "settings.json");
}
