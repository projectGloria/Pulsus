using System.IO;
using Pulsus.Core.Hosting;
using Serilog;

namespace Pulsus.App;

internal static class Logging
{
    public static void Configure()
    {
        Directory.CreateDirectory(AppPaths.LogDirectory);
        Log.Logger = new LoggerConfiguration()
            .MinimumLevel.Information()
            .WriteTo.File(Path.Combine(AppPaths.LogDirectory, "pulsus-.log"),
                rollingInterval: RollingInterval.Day,
                retainedFileCountLimit: 7,
                fileSizeLimitBytes: 5 * 1024 * 1024,
                rollOnFileSizeLimit: true,
                // shared: a second instance (or --dump-sensors next to the running widget) can log without a lock error.
                shared: true)
            .CreateLogger();
    }
}
