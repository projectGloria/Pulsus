using System.Diagnostics;
using System.Globalization;
using System.Text;
using LibreHardwareMonitor.Hardware;
using Pulsus.Core.Metrics;
using Pulsus.Core.Sensors;
using Pulsus.Sensors.Diagnostics;
using Pulsus.Sensors.Windows;
using Serilog;

namespace Pulsus.Sensors.Lhm;

/// <summary>Phase 1 proof of detection: opens LHM, updates twice and writes the whole hardware/sensor tree as text.</summary>
public static class SensorTreeDumper
{
    public static string Dump(DriverStatus driver, out string lhmReport)
    {
        var sw = Stopwatch.StartNew();
        Computer computer = LhmComputerFactory.Create();
        var sb = new StringBuilder();
        try
        {
            computer.Open();
            long openMs = sw.ElapsedMilliseconds;

            // Load %, throughput and clock sensors are deltas: the first Update() only primes them.
            using var perfCounter = new ProcessorPerformanceCounter();
            var visitor = new UpdateVisitor();
            computer.Accept(visitor);
            Thread.Sleep(1000);
            computer.Accept(visitor);
            float? processorPerformance = perfCounter.Read();

            AppendHeader(sb, driver, openMs);
            int hardwareCount = 0, sensorCount = 0, nullCount = 0;
            foreach (IHardware hw in computer.Hardware)
                AppendHardware(sb, hw, 0, ref hardwareCount, ref sensorCount, ref nullCount);

            sb.AppendLine();
            sb.AppendLine(CultureInfo.InvariantCulture,
                $"Summary: {hardwareCount} hardware nodes, {sensorCount} sensors, {nullCount} without a value, {sw.ElapsedMilliseconds} ms total.");

            AppendSelection(sb, LhmCatalogBuilder.Build(computer, driver.Ring0Available), processorPerformance);

            lhmReport = computer.GetReport();
        }
        finally
        {
            computer.Close();
        }

        Log.Information("Sensor dump finished in {Ms} ms (elevated={Elevated}, pawnio={PawnIo})",
            sw.ElapsedMilliseconds, driver.IsElevated, driver.PawnIoInstalled);
        return sb.ToString();
    }

    private static void AppendHeader(StringBuilder sb, DriverStatus d, long openMs)
    {
        string version = d.PawnIoVersion is null ? "" : $" ({d.PawnIoVersion})";
        string hvci = d.MemoryIntegrityRunning?.ToString() ?? "unknown";
        sb.AppendLine(CultureInfo.InvariantCulture, $"Pulsus sensor dump  {DateTime.Now:yyyy-MM-dd HH:mm:ss}");
        sb.AppendLine(CultureInfo.InvariantCulture, $"OS: {Environment.OSVersion.VersionString}  ({Environment.ProcessorCount} logical CPUs)");
        sb.AppendLine(CultureInfo.InvariantCulture, $"Elevated: {d.IsElevated}");
        sb.AppendLine(CultureInfo.InvariantCulture, $"PawnIO installed: {d.PawnIoInstalled}{version}  device opened: {d.PawnIoDeviceOpened}");
        sb.AppendLine(CultureInfo.InvariantCulture, $"Memory Integrity (HVCI) running: {hvci}");
        sb.AppendLine(CultureInfo.InvariantCulture, $"Ring0 sensors available: {d.Ring0Available}");
        if (d.Problem is { } problem)
            sb.AppendLine(CultureInfo.InvariantCulture, $"=> {problem}");
        sb.AppendLine(CultureInfo.InvariantCulture, $"LHM Computer.Open: {openMs} ms");
        sb.AppendLine();
    }

    private static void AppendHardware(StringBuilder sb, IHardware hw, int depth, ref int hwCount, ref int sensorCount, ref int nullCount)
    {
        hwCount++;
        string indent = new(' ', depth * 2);
        sb.AppendLine(CultureInfo.InvariantCulture, $"{indent}[{hw.HardwareType}] {hw.Name}  ({hw.Identifier})");

        foreach (ISensor s in hw.Sensors.OrderBy(s => s.SensorType).ThenBy(s => s.Index))
        {
            sensorCount++;
            if (s.Value is null) nullCount++;
            sb.AppendLine(CultureInfo.InvariantCulture,
                $"{indent}  {s.SensorType,-12} {s.Name,-34} {Fmt(s.Value),10} min {Fmt(s.Min),10} max {Fmt(s.Max),10}  {s.Identifier}");
        }

        foreach (IHardware sub in hw.SubHardware)
            AppendHardware(sb, sub, depth + 1, ref hwCount, ref sensorCount, ref nullCount);
    }

    /// <summary>Shows what the widget would display and why, so a wrong pick can be diagnosed from one file.</summary>
    private static void AppendSelection(StringBuilder sb, SensorCatalog catalog, float? processorPerformance)
    {
        sb.AppendLine();
        sb.AppendLine("Auto-selection (metric -> value, reason):");
        string? device = null;
        int picked = 0, hidden = 0;
        foreach (MetricSelection sel in SensorSelector.SelectAll(catalog))
        {
            if (sel.Device.Id != device)
            {
                device = sel.Device.Id;
                sb.AppendLine(CultureInfo.InvariantCulture, $"  [{sel.Device.Kind}] {sel.Device.Name}");
            }
            float? value = sel.Pick?.Combine(id => catalog.Find(id)?.Value);
            if (sel.Pick is null) hidden++; else picked++;
            string shown = sel.Pick is null ? "hidden" : Fmt(value);
            sb.AppendLine(CultureInfo.InvariantCulture, $"    {sel.Metric,-16} {shown,10}  {sel.Reason}");
            Log.Information("Selected {Metric} on {Device}: {Reason}", sel.Metric, sel.Device.Name, sel.Reason);
        }

        foreach (HardwareDescriptor cpu in catalog.Hardware.Where(h => h.Kind == HardwareKind.Cpu))
        {
            IReadOnlyList<CoreLoad> cores = SensorSelector.SelectCoreLoads(catalog, cpu.Id);
            string loads = string.Join(" ", cores.Select(c => $"#{c.Core}:{Fmt(c.Pick.Combine(id => catalog.Find(id)?.Value))}"));
            sb.AppendLine(CultureInfo.InvariantCulture, $"  Per-core load ({cores.Count} cores, threads averaged): {loads}");

            float? maxClock = SensorSelector.Select(catalog, MetricKind.CpuClockMax, cpu).Pick?.Combine(id => catalog.Find(id)?.Value);
            double? baseClock = ProcessorInfo.QueryBaseClockMhz();
            TurboState turbo = TurboHeuristic.Evaluate(maxClock, baseClock, processorPerformance);
            sb.AppendLine(CultureInfo.InvariantCulture,
                $"  Turbo: {turbo}  (max core clock {Fmt(maxClock)} MHz, base {baseClock?.ToString(CultureInfo.InvariantCulture) ?? "-"} MHz, PDH % Processor Performance {Fmt(processorPerformance)})");
            Log.Information("Turbo {Turbo}: maxClock={MaxClock} base={Base} perf={Perf}", turbo, maxClock, baseClock, processorPerformance);
        }

        sb.AppendLine(CultureInfo.InvariantCulture, $"Selection: {picked} metrics shown, {hidden} hidden.");
    }

    private static string Fmt(float? v) => v is { } f ? f.ToString("0.###", CultureInfo.InvariantCulture) : "-";
}
