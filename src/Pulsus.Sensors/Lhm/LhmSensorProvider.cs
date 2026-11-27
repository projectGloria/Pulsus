using LibreHardwareMonitor.Hardware;
using Pulsus.Core.Sensors;
using Pulsus.Sensors.Diagnostics;
using Pulsus.Sensors.Windows;
using Serilog;

namespace Pulsus.Sensors.Lhm;

/// <summary>Real readings from LibreHardwareMonitorLib plus the PDH/WMI fallbacks. Polling thread only.</summary>
public sealed class LhmSensorProvider : ISensorProvider
{
    private readonly Dictionary<SensorId, ISensor> _sensors = [];
    private readonly HashSet<string> _failedHardware = [];
    private Computer? _computer;
    private ProcessorPerformanceCounter? _performance;
    private PdhDiskSensors? _pdhDisks;

    public float? ProcessorPerformancePercent { get; private set; }
    public double? BaseClockMhz { get; private set; }
    public bool IsDemo => false;
    public string? DegradedReason { get; private set; }

    public SensorCatalog Open()
    {
        Close(); // Re-enumeration after hot-plug starts from a clean tree.

        DriverStatus driver = DriverStatus.Detect();
        DegradedReason = driver.Problem;
        Log.Information("Driver status: elevated={Elevated} pawnio={PawnIo} opened={Opened} hvci={Hvci}",
            driver.IsElevated, driver.PawnIoInstalled, driver.PawnIoDeviceOpened, driver.MemoryIntegrityRunning);

        _computer = LhmComputerFactory.Create();
        _computer.Open();
        BaseClockMhz = ProcessorInfo.QueryBaseClockMhz();
        _performance = new ProcessorPerformanceCounter();
        // LHM lists storage only when elevated; never both sources, or every disk would show up twice.
        if (_computer.Hardware.Any(h => h.HardwareType == HardwareType.Storage))
            Log.Information("Disks from LibreHardwareMonitor");
        else
            _pdhDisks = new PdhDiskSensors();

        // Load, throughput and PDH values are deltas between two updates; the first one only primes them.
        // Selecting on a primed tree keeps those sensors from being judged "no reading" at startup.
        Update();
        Thread.Sleep(500);
        Update();

        foreach (IHardware hw in _computer.Hardware)
            Index(hw);
        SensorCatalog catalog = LhmCatalogBuilder.Build(_computer, driver.Ring0Available);
        if (_pdhDisks is null)
            return catalog;
        return new SensorCatalog(catalog.Hardware.Concat(_pdhDisks.Hardware),
            catalog.Sensors.Concat(_pdhDisks.Sensors), catalog.Ring0Available);
    }

    public void Update()
    {
        if (_computer is null) return;
        foreach (IHardware hw in _computer.Hardware)
            UpdateHardware(hw);
        ProcessorPerformancePercent = _performance?.Read();
        _pdhDisks?.Update();
    }

    public float? Read(SensorId id) =>
        _sensors.TryGetValue(id, out ISensor? sensor) ? sensor.Value : _pdhDisks?.Read(id);

    public void Dispose() => Close();

    /// <summary>
    /// One device failing (a USB controller unplugged mid-read, a driver hiccup) must not stop the others
    /// from updating, so each node is isolated and logged only the first time.
    /// </summary>
    private void UpdateHardware(IHardware hw)
    {
        try
        {
            hw.Update();
        }
        catch (Exception ex)
        {
            if (_failedHardware.Add(hw.Identifier.ToString()))
                Log.Warning(ex, "Updating {Hardware} ({Id}) failed; its readings stay stale or missing", hw.Name, hw.Identifier);
        }
        foreach (IHardware sub in hw.SubHardware)
            UpdateHardware(sub);
    }

    private void Index(IHardware hw)
    {
        foreach (ISensor s in hw.Sensors)
            _sensors.TryAdd(LhmCatalogBuilder.IdOf(s), s); // Same first-wins rule as SensorCatalog.
        foreach (IHardware sub in hw.SubHardware)
            Index(sub);
    }

    private void Close()
    {
        _sensors.Clear();
        _failedHardware.Clear();
        _performance?.Dispose();
        _performance = null;
        _pdhDisks?.Dispose();
        _pdhDisks = null;
        try
        {
            _computer?.Close();
        }
        catch (Exception ex)
        {
            Log.Warning(ex, "Closing LibreHardwareMonitor failed");
        }
        _computer = null;
    }
}
