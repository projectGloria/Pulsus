using System.ComponentModel;
using System.Diagnostics;
using System.Management;
using Pulsus.Core.Sensors;
using Serilog;

namespace Pulsus.Sensors.Windows;

/// <summary>
/// Disk activity, throughput and used space from Windows performance counters (PDH) and the volumes'
/// free space. LHM only lists storage devices when elevated; these work for any user, so the disk cards
/// still appear in a normal run. No temperature: that needs SMART, which needs admin.
/// Polling thread only, like the provider that owns it.
/// </summary>
public sealed class PdhDiskSensors : IDisposable
{
    private readonly List<Disk> _disks = [];
    private readonly Dictionary<SensorId, float?> _values = [];

    private sealed record Disk(PhysicalDiskInstance Instance, string Name,
        PerformanceCounter Idle, PerformanceCounter Read, PerformanceCounter Write);

    public PdhDiskSensors()
    {
        string[] instances;
        try
        {
            instances = new PerformanceCounterCategory("PhysicalDisk").GetInstanceNames();
        }
        catch (Exception ex) when (IsCounterFailure(ex))
        {
            // Category missing or disk counters disabled (diskperf -n, lodctr /d).
            Log.Warning(ex, "PDH PhysicalDisk counters unavailable; no disk cards without admin");
            return;
        }

        Dictionary<int, string> models = QueryModels();
        foreach (string name in instances.Order(StringComparer.Ordinal))
        {
            if (PhysicalDiskInstance.Parse(name) is not { } instance)
                continue;
            PerformanceCounter? idle = null, read = null, write = null;
            try
            {
                idle = new PerformanceCounter("PhysicalDisk", "% Idle Time", name, readOnly: true);
                read = new PerformanceCounter("PhysicalDisk", "Disk Read Bytes/sec", name, readOnly: true);
                write = new PerformanceCounter("PhysicalDisk", "Disk Write Bytes/sec", name, readOnly: true);
                // Rate counters return 0 on their first sample; this one only sets the baseline.
                idle.NextValue();
                read.NextValue();
                write.NextValue();
                _disks.Add(new Disk(instance, instance.DisplayName(models.GetValueOrDefault(instance.DiskNumber)), idle, read, write));
            }
            catch (Exception ex) when (IsCounterFailure(ex))
            {
                Log.Warning(ex, "PDH counters for disk '{Instance}' unavailable", name);
                idle?.Dispose();
                read?.Dispose();
                write?.Dispose();
            }
        }
        Log.Information("PDH disks: {Disks}", _disks.Select(d => $"{d.Instance.InstanceName} = {d.Name}"));
    }

    public IEnumerable<HardwareDescriptor> Hardware =>
        _disks.Select(d => new HardwareDescriptor(d.Instance.HardwareId, d.Name, HardwareKind.Storage));

    /// <summary>Descriptors carrying the latest values, so call after at least one <see cref="Update"/>.</summary>
    public IEnumerable<SensorDescriptor> Sensors =>
        _disks.SelectMany(d => Ids(d).Select(id => new SensorDescriptor(id, d.Name, HardwareKind.Storage, Read(id))));

    public void Update()
    {
        foreach (Disk disk in _disks)
        {
            SensorId[] ids = Ids(disk);
            // PDH's busy-time counters can drift past 100 % under queued I/O; idle time stays sane, so derive from it.
            _values[ids[0]] = Next(disk.Idle) is { } idle ? Math.Clamp(100f - idle, 0f, 100f) : null;
            _values[ids[1]] = Next(disk.Read);
            _values[ids[2]] = Next(disk.Write);
            _values[ids[3]] = UsedPercent(disk.Instance.Volumes);
        }
    }

    public float? Read(SensorId id) => _values.TryGetValue(id, out float? v) ? v : null;

    public void Dispose()
    {
        foreach (Disk disk in _disks)
        {
            disk.Idle.Dispose();
            disk.Read.Dispose();
            disk.Write.Dispose();
        }
        _disks.Clear();
        _values.Clear();
    }

    private static SensorId[] Ids(Disk d) =>
    [
        new(d.Instance.HardwareId, SensorKind.Load, PhysicalDiskInstance.ActivitySensor),
        new(d.Instance.HardwareId, SensorKind.Throughput, PhysicalDiskInstance.ReadSensor),
        new(d.Instance.HardwareId, SensorKind.Throughput, PhysicalDiskInstance.WriteSensor),
        new(d.Instance.HardwareId, SensorKind.Load, PhysicalDiskInstance.UsedSpaceSensor),
    ];

    // An instance vanishes when its disk is removed; the reading goes missing until the next enumeration drops it.
    private static float? Next(PerformanceCounter counter)
    {
        try { return counter.NextValue(); }
        catch (InvalidOperationException) { return null; }
    }

    /// <summary>Used share across all of the disk's lettered volumes; null when it has none or none are ready.</summary>
    private static float? UsedPercent(IReadOnlyList<string> volumes)
    {
        long total = 0, free = 0;
        foreach (string volume in volumes)
        {
            try
            {
                var drive = new DriveInfo(volume);
                if (!drive.IsReady) continue; // Empty card reader, locked BitLocker volume.
                total += drive.TotalSize;
                free += drive.TotalFreeSpace;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
            {
                // Volume dismounted between enumeration and this read; skip it this tick.
            }
        }
        return total > 0 ? (float)(100.0 * (total - free) / total) : null;
    }

    /// <summary>PDH's disk number is Win32_DiskDrive.Index; the model is the only friendly name either one has.</summary>
    private static Dictionary<int, string> QueryModels()
    {
        var models = new Dictionary<int, string>();
        try
        {
            using var searcher = new ManagementObjectSearcher("SELECT Index, Model FROM Win32_DiskDrive");
            foreach (ManagementBaseObject drive in searcher.Get())
                using (drive)
                    if (drive["Index"] is uint index && drive["Model"] is string model)
                        models[(int)index] = model;
        }
        catch (ManagementException ex)
        {
            Log.Warning(ex, "WMI Win32_DiskDrive query failed; disks are shown as 'Disk n'");
        }
        return models;
    }

    private static bool IsCounterFailure(Exception ex) =>
        ex is InvalidOperationException or UnauthorizedAccessException or Win32Exception;
}
