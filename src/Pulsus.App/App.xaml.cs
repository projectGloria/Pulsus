using System.IO;
using System.Windows;
using System.Windows.Threading;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Pulsus.App.Services;
using Pulsus.App.ViewModels;
using Pulsus.Core.Hosting;
using Pulsus.Core.Sensors;
using Pulsus.Core.Settings;
using Pulsus.Sensors.Demo;
using Pulsus.Sensors.Diagnostics;
using Pulsus.Sensors.Lhm;
using Serilog;

namespace Pulsus.App;

public partial class App : Application
{
    private IHost? _host;
    private SingleInstance? _instance;

    // async void is the only shape OnStartup allows; every await below is guarded by the try/catch.
    protected override async void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        Logging.Configure();
        Log.Information("Pulsus starting, args: {Args}", e.Args);
        DispatcherUnhandledException += (_, args) => Log.Error(args.Exception, "Unhandled UI exception");
        AppDomain.CurrentDomain.UnhandledException += (_, args) =>
            Log.Fatal(args.ExceptionObject as Exception, "Unhandled exception, terminating: {Terminating}", args.IsTerminating);

        // The dump is a one-shot diagnostic, so it may run next to a live widget and skips the instance check.
        if (HasArg(e, "--dump-sensors"))
        {
            Shutdown(RunSensorDump());
            return;
        }

        _instance = SingleInstance.TryAcquire();
        if (_instance is null)
        {
            Log.Information("Pulsus is already running; asked it to come forward");
            Shutdown(0);
            return;
        }

        try
        {
            var store = new SettingsStore(AppPaths.SettingsFile);
            _host = BuildHost(store, LoadSettings(store), demo: HasArg(e, "--demo"));
            var window = _host.Services.GetRequiredService<MainWindow>();
            window.Closed += (_, _) => Shutdown();
            _instance.ListenForActivation(() => Dispatcher.BeginInvoke(window.BringToFront));
            window.Show();
            await _host.StartAsync();
        }
        catch (Exception ex)
        {
            Log.Fatal(ex, "Startup failed");
            MessageBox.Show($"Pulsus could not start:\n{ex.Message}\n\nDetails are in {AppPaths.LogDirectory}",
                "Pulsus", MessageBoxButton.OK, MessageBoxImage.Error);
            Shutdown(1);
        }
    }

    protected override void OnExit(ExitEventArgs e)
    {
        if (_host is not null)
        {
            // Off the UI thread: StopAsync blocks on the poller, which may be waiting to BeginInvoke onto this thread.
            Task.Run(() => _host.StopAsync(TimeSpan.FromSeconds(5))).GetAwaiter().GetResult();
            _host.Dispose();
        }
        _instance?.Dispose();
        Log.Information("Pulsus exiting with code {Code}", e.ApplicationExitCode);
        Log.CloseAndFlush();
        base.OnExit(e);
    }

    private IHost BuildHost(SettingsStore store, PulsusSettings settings, bool demo)
    {
        // DisableDefaults: no appsettings.json, environment config or console logging; settings.json is ours.
        HostApplicationBuilder builder = Host.CreateApplicationBuilder(new HostApplicationBuilderSettings { DisableDefaults = true });
        IServiceCollection services = builder.Services;
        services.AddSerilog();
        // The host still installs a console lifetime; its "Press Ctrl+C" lines mean nothing in a GUI's log.
        services.Configure<ConsoleLifetimeOptions>(o => o.SuppressStatusMessages = true);
        services.AddSingleton(settings);
        services.AddSingleton(store);
        services.AddSingleton(Dispatcher);
        // Both hold static OS event subscriptions; the container disposes them with the host, which unsubscribes.
        services.AddSingleton<NetworkRoutes>();
        services.AddSingleton<ThemeService>();
        if (demo)
        {
            Log.Warning("Demo mode: all readings are invented by DemoSensorProvider");
            services.AddSingleton<ISensorProvider, DemoSensorProvider>();
        }
        else
        {
            services.AddSingleton<ISensorProvider, LhmSensorProvider>();
        }
        services.AddSingleton<MainViewModel>();
        services.AddSingleton<IMetricSink>(sp => sp.GetRequiredService<MainViewModel>());
        services.AddSingleton<PollingService>();
        services.AddHostedService(sp => sp.GetRequiredService<PollingService>());
        services.AddSingleton<MainWindow>();
        return builder.Build();
    }

    private static PulsusSettings LoadSettings(SettingsStore store)
    {
        SettingsLoadResult result = store.Load();
        if (result.Outcome is SettingsLoadOutcome.Corrupt or SettingsLoadOutcome.NewerVersion)
            Log.Warning("Settings {Outcome}: {Detail}; using defaults (old file kept at {Backup})",
                result.Outcome, result.Detail, store.BackupPath);
        else
            Log.Information("Settings {Outcome} from {Path}", result.Outcome, AppPaths.SettingsFile);
        return result.Settings;
    }

    private static bool HasArg(StartupEventArgs e, string arg) => e.Args.Contains(arg, StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// Writes the tree to a file as well as the parent console: an elevated run through UAC
    /// gets a separate window that closes as soon as it finishes.
    /// </summary>
    private static int RunSensorDump()
    {
        try
        {
            DriverStatus driver = DriverStatus.Detect();
            string dump = SensorTreeDumper.Dump(driver, out string lhmReport);
            string suffix = driver.IsElevated ? "elevated" : "user";
            Directory.CreateDirectory(AppPaths.DataDirectory);
            string dumpPath = Path.Combine(AppPaths.DataDirectory, $"sensor-dump-{suffix}.txt");
            File.WriteAllText(dumpPath, dump);
            File.WriteAllText(Path.Combine(AppPaths.DataDirectory, $"lhm-report-{suffix}.txt"), lhmReport);

            ConsoleOutput.Write(dump + Environment.NewLine + $"Written to {dumpPath}" + Environment.NewLine);
            return 0;
        }
        catch (Exception ex)
        {
            Log.Fatal(ex, "Sensor dump failed");
            ConsoleOutput.Write($"Sensor dump failed: {ex}{Environment.NewLine}");
            return 1;
        }
    }
}
