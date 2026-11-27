using System.Diagnostics;
using System.Management;
using Serilog;

namespace Pulsus.Sensors.Windows;

/// <summary>Static CPU facts from WMI; read once per enumeration, since they don't change at runtime.</summary>
public static class ProcessorInfo
{
    /// <summary>
    /// Win32_Processor.MaxClockSpeed is the rated base clock (2304 MHz on an i7-11800H), not the boost
    /// clock, despite the name. That is exactly the baseline turbo detection needs.
    /// </summary>
    public static double? QueryBaseClockMhz()
    {
        try
        {
            using var searcher = new ManagementObjectSearcher("SELECT MaxClockSpeed FROM Win32_Processor");
            foreach (ManagementBaseObject cpu in searcher.Get())
                using (cpu)
                    if (cpu["MaxClockSpeed"] is uint mhz && mhz > 0)
                        return mhz;
        }
        catch (ManagementException ex)
        {
            Log.Warning(ex, "WMI Win32_Processor query failed; turbo detection falls back to PDH only");
        }
        return null;
    }
}

/// <summary>
/// PDH "% Processor Performance": current frequency relative to nominal, above 100 while boosting.
/// Works without admin or the PawnIO driver, unlike LHM's MSR-based clocks.
/// </summary>
public sealed class ProcessorPerformanceCounter : IDisposable
{
    private readonly PerformanceCounter? _counter;

    public ProcessorPerformanceCounter()
    {
        try
        {
            _counter = new PerformanceCounter("Processor Information", "% Processor Performance", "_Total", readOnly: true);
            _counter.NextValue(); // Rate counters return 0 on the first sample; prime it now.
        }
        catch (Exception ex) when (ex is InvalidOperationException or UnauthorizedAccessException or System.ComponentModel.Win32Exception)
        {
            // Counter category missing or disabled (lodctr /d); turbo then relies on clocks alone.
            Log.Warning(ex, "PDH '% Processor Performance' unavailable");
            _counter?.Dispose();
            _counter = null;
        }
    }

    public bool IsAvailable => _counter is not null;

    public float? Read()
    {
        if (_counter is null) return null;
        try { return _counter.NextValue(); }
        catch (InvalidOperationException) { return null; }
    }

    public void Dispose() => _counter?.Dispose();
}
