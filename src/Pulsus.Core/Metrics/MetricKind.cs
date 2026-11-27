namespace Pulsus.Core.Metrics;

/// <summary>Everything a tile can show. Each metric is resolved per device (one CPU, each GPU, each NIC...).</summary>
public enum MetricKind
{
    CpuTemperature, CpuHottestCore, CpuLoad, CpuClock, CpuClockMax, CpuPower, CpuVoltage, CpuFan,
    GpuTemperature, GpuHotspot, GpuLoad, GpuClock, GpuMemoryUsed, GpuMemoryTotal, GpuPower, GpuFan,
    RamLoad, RamUsed, RamAvailable,
    NetUpload, NetDownload,
    DiskTemperature, DiskActivity, DiskRead, DiskWrite, DiskUsedSpace,
    BatteryCharge, BatteryRate,
}
