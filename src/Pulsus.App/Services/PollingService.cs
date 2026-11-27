using System.Windows.Threading;
using Microsoft.Extensions.Hosting;
using Pulsus.Core.Metrics;
using Pulsus.Core.Sensors;
using Pulsus.Core.Settings;
using Serilog;

namespace Pulsus.App.Services;

/// <summary>
/// Owns the sensor provider and polls it on one dedicated background thread, so slow hardware reads
/// (SMBus, NVAPI, WMI can each take tens of ms) never stall the UI. Each tick does one provider update,
/// fills one preallocated snapshot and makes one dispatcher call.
/// </summary>
public sealed class PollingService : IHostedService, IDisposable
{
    private readonly ISensorProvider _provider;
    private readonly IMetricSink _sink;
    private readonly PulsusSettings _settings;
    private readonly Dispatcher _dispatcher;
    private readonly CancellationTokenSource _stop = new();
    private readonly PeriodicTimer _timer;
    private Thread? _thread;

    // Two snapshots: the UI reads one while the poller may fill the other. A tick is skipped while the
    // UI still holds the last one (it is busy or the window is being dragged), so no buffer is ever shared.
    private readonly MetricSnapshot?[] _buffers = new MetricSnapshot?[2];
    private readonly Action[] _deliver = new Action[2];
    private int _uiHoldsSnapshot;
    private int _next;

    public PollingService(ISensorProvider provider, IMetricSink sink, PulsusSettings settings, Dispatcher dispatcher)
    {
        _provider = provider;
        _sink = sink;
        _settings = settings;
        _dispatcher = dispatcher;
        _timer = new PeriodicTimer(TimeSpan.FromMilliseconds(settings.PollIntervalMs));
        for (int i = 0; i < 2; i++)
        {
            int slot = i;
            _deliver[i] = () => Deliver(slot);
        }
    }

    public Task StartAsync(CancellationToken cancellationToken)
    {
        _thread = new Thread(Run)
        {
            Name = "Pulsus poller",
            IsBackground = true,
            // Monitoring must not compete with the workload it is watching.
            Priority = ThreadPriority.BelowNormal,
        };
        _thread.Start();
        return Task.CompletedTask;
    }

    public Task StopAsync(CancellationToken cancellationToken)
    {
        _stop.Cancel();
        _timer.Dispose(); // Wakes a pending WaitForNextTickAsync so the loop exits now, not a tick later.
        // The thread closes LHM itself; give it a moment so the driver handle is released cleanly.
        if (_thread is { } t && !t.Join(TimeSpan.FromSeconds(3)))
            Log.Warning("Poller thread did not stop within 3 s");
        return Task.CompletedTask;
    }

    public void Dispose()
    {
        _stop.Dispose();
        _timer.Dispose();
    }

    private void Run()
    {
        try
        {
            MetricSampler? sampler = OpenSensors();
            if (sampler is not null)
                Loop(sampler);
        }
        finally
        {
            _provider.Dispose();
            Log.Information("Poller stopped");
        }
    }

    private MetricSampler? OpenSensors()
    {
        try
        {
            var started = DateTime.UtcNow;
            SensorCatalog catalog = _provider.Open();
            Dictionary<string, SensorId> overrides = _settings.ParseSensorOverrides(out List<string> invalid);
            foreach (string key in invalid)
                Log.Warning("Ignoring sensor override {Key}: value is not a valid sensor id", key);

            IReadOnlyList<MetricSelection> slots = SensorSelector.SelectAll(catalog, overrides);
            string? cpuId = SensorSelector.Devices(catalog).FirstOrDefault(h => h.Kind == HardwareKind.Cpu)?.Id;
            var layout = new MetricLayout(catalog, slots,
                cpuId is null ? [] : SensorSelector.SelectCoreLoads(catalog, cpuId));
            foreach (MetricSelection s in layout.Slots)
                Log.Information("{Metric} on {Device}: {State} - {Reason}",
                    s.Metric, s.Device.Name, s.Pick is null ? "hidden" : "shown", s.Reason);
            Log.Information("Sensors ready in {Ms:0} ms: {Shown} metrics shown, {Hidden} hidden, {Cores} core loads",
                (DateTime.UtcNow - started).TotalMilliseconds,
                layout.Slots.Count(s => s.Pick is not null), layout.Slots.Count(s => s.Pick is null), layout.CoreLoads.Count);

            var sampler = new MetricSampler(_provider, layout,
                (id, ex) => Log.Warning(ex, "Reading {Sensor} failed; it shows as missing from now on", id));
            _buffers[0] = sampler.CreateSnapshot();
            _buffers[1] = sampler.CreateSnapshot();
            bool demo = _provider.IsDemo;
            string? degraded = _provider.DegradedReason;
            _dispatcher.BeginInvoke(() => _sink.OnSensorsReady(layout, demo, degraded));
            return sampler;
        }
        catch (Exception ex) when (!_stop.IsCancellationRequested)
        {
            // Nothing to show without a provider, but the window should say why instead of sitting empty.
            Log.Error(ex, "Opening sensors failed");
            _dispatcher.BeginInvoke(() => _sink.OnSensorsFailed("Sensors could not be opened. Details are in the log."));
            return null;
        }
    }

    private void Loop(MetricSampler sampler)
    {
        long sequence = 0;
        // Blocking on the timer is the point of this thread; the Task from AsTask() is the only per-tick allocation.
        while (!_stop.IsCancellationRequested && WaitForTick())
        {
            if (Volatile.Read(ref _uiHoldsSnapshot) == 1)
                continue;

            try
            {
                _provider.Update();
            }
            catch (Exception ex)
            {
                // Providers isolate per-device failures; reaching here means the whole update broke. Keep polling.
                Log.Warning(ex, "Sensor update failed");
                continue;
            }

            int slot = _next;
            _next ^= 1;
            sampler.Fill(_buffers[slot]!, ++sequence, DateTime.UtcNow);
            Volatile.Write(ref _uiHoldsSnapshot, 1);
            _dispatcher.BeginInvoke(DispatcherPriority.Normal, _deliver[slot]);
        }
    }

    private bool WaitForTick()
    {
        try
        {
            return _timer.WaitForNextTickAsync(_stop.Token).AsTask().GetAwaiter().GetResult();
        }
        catch (OperationCanceledException)
        {
            return false;
        }
    }

    private void Deliver(int slot)
    {
        try
        {
            _sink.OnSnapshot(_buffers[slot]!);
        }
        finally
        {
            Volatile.Write(ref _uiHoldsSnapshot, 0);
        }
    }
}
