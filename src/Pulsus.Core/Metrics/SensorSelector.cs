using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using Pulsus.Core.Sensors;

namespace Pulsus.Core.Metrics;

/// <summary>
/// Chooses which sensor feeds each metric. Vendors and LHM versions name the same reading differently
/// ("CPU Package" on Intel, "Core (Tctl/Tdie)" on Ryzen), so every metric has a ranked list of name
/// rules and the first rule with a usable reading wins. A user override from the Sensors page beats all rules.
/// </summary>
public static class SensorSelector
{
    public static string OverrideKey(MetricKind metric, string hardwareId) => $"{metric}@{hardwareId}";

    public static IReadOnlyList<MetricSelection> SelectAll(SensorCatalog catalog, IReadOnlyDictionary<string, SensorId>? overrides = null)
    {
        var result = new List<MetricSelection>();
        foreach (HardwareDescriptor device in Devices(catalog))
            foreach (MetricRule rule in SensorRules.All)
                if (rule.Owner(device.Kind))
                    result.Add(Select(catalog, rule, device, overrides));
        return result;
    }

    public static MetricSelection Select(SensorCatalog catalog, MetricKind metric, HardwareDescriptor device,
        IReadOnlyDictionary<string, SensorId>? overrides = null) =>
        Select(catalog, SensorRules.For(metric), device, overrides);

    /// <summary>Devices the widget can show; NDIS filter bindings and the page-file "Virtual Memory" node are not devices.</summary>
    public static IEnumerable<HardwareDescriptor> Devices(SensorCatalog catalog) =>
        catalog.Hardware.Where(h => h.Kind != HardwareKind.VirtualMemory
            && !(h.Kind == HardwareKind.Network && NetworkAdapterFilter.IsFilterDriverBinding(h.Name)));

    public static IReadOnlyList<CoreLoad> SelectCoreLoads(SensorCatalog catalog, string cpuHardwareId)
    {
        var byCore = new SortedDictionary<int, List<SensorId>>();
        foreach (SensorDescriptor s in catalog.SensorsOf(cpuHardwareId, SensorKind.Load))
        {
            Match m = SensorRules.CoreLoadName.Match(s.Name);
            if (!m.Success || Unusable(s, catalog.Ring0Available) is not null) continue;
            int core = int.Parse(m.Groups[1].ValueSpan, CultureInfo.InvariantCulture);
            if (!byCore.TryGetValue(core, out List<SensorId>? list))
                byCore[core] = list = [];
            list.Add(s.Id);
        }
        return byCore.Select(kv => new CoreLoad(kv.Key, new SensorPick(kv.Value, Aggregation.Average))).ToList();
    }

    private static MetricSelection Select(SensorCatalog catalog, MetricRule rule, HardwareDescriptor device,
        IReadOnlyDictionary<string, SensorId>? overrides)
    {
        string overrideNote = "";
        if (overrides is not null && overrides.TryGetValue(OverrideKey(rule.Metric, device.Id), out SensorId wanted))
        {
            if (catalog.Find(wanted) is { } chosen)
                return new MetricSelection(rule.Metric, device, SensorPick.Single(wanted),
                    $"user override '{chosen.Name}' on {chosen.HardwareName}", IsOverride: true);
            // The overridden device may be unplugged or renamed by a driver update; fall back rather than go blank.
            overrideNote = $"override '{wanted.Name}' not found, ";
        }

        List<SensorDescriptor> candidates = Candidates(catalog, rule, device).ToList();
        var skipped = new List<string>();

        for (int rank = 0; rank < rule.Ranked.Length; rank++)
        {
            NameRule nameRule = rule.Ranked[rank];
            var usable = new List<SensorDescriptor>();
            foreach (SensorDescriptor s in candidates)
            {
                if (!nameRule.Pattern.IsMatch(s.Name)) continue;
                if (Unusable(s, catalog.Ring0Available) is { } why) skipped.Add($"'{s.Name}': {why}");
                else usable.Add(s);
            }
            if (usable.Count == 0) continue;

            SensorPick pick = nameRule.Aggregation == Aggregation.Single
                ? SensorPick.Single(usable[0].Id)
                : new SensorPick(usable.Select(s => s.Id).Distinct().ToList(), nameRule.Aggregation);

            string what = nameRule.Aggregation == Aggregation.Single
                ? $"'{usable[0].Name}'"
                : $"{nameRule.Aggregation.ToString().ToLowerInvariant()} of {pick.Sources.Count} '{nameRule.Label}' sensors";
            if (usable[0].HardwareId != device.Id) what += $" on {usable[0].HardwareName}";

            return new MetricSelection(rule.Metric, device, pick,
                $"{overrideNote}{what} (rule {rank + 1}/{rule.Ranked.Length}){SkipNote(skipped)}", IsOverride: false);
        }

        string none = candidates.Count == 0
            ? $"no {rule.Kind} sensors on this device"
            : $"no {rule.Kind} sensor matched any of {rule.Ranked.Length} rules";
        return new MetricSelection(rule.Metric, device, null, $"{overrideNote}{none}{SkipNote(skipped)}", IsOverride: false);
    }

    private static IEnumerable<SensorDescriptor> Candidates(SensorCatalog catalog, MetricRule rule, HardwareDescriptor device)
    {
        IEnumerable<SensorDescriptor> own = catalog.SensorsOf(device.Id, rule.Kind);
        if (rule.Extra is null) return own;
        // Fan and Vcore readings for the CPU live on the motherboard's Super I/O chip, not on the CPU node.
        IEnumerable<SensorDescriptor> extra = catalog.Hardware
            .Where(h => rule.Extra(h.Kind))
            .SelectMany(h => catalog.SensorsOf(h.Id, rule.Kind));
        return own.Concat(extra);
    }

    /// <summary>Returns why a sensor can't be trusted, or null if it can.</summary>
    public static string? Unusable(SensorDescriptor s, bool ring0Available)
    {
        if (s.Value is not { } v) return "no reading";
        if (!float.IsFinite(v)) return "invalid reading";
        // Without PawnIO, LHM leaves MSR-backed CPU sensors (and the Intel iGPU's power) at 0 instead of null.
        // A real 0 W package or 0 MHz clock is impossible, so a 0 here is the missing driver, not data.
        if (!ring0Available && v == 0 && NeedsRing0(s)) return "reads 0 without the PawnIO driver";
        return null;
    }

    private static bool NeedsRing0(SensorDescriptor s) => s.HardwareKind switch
    {
        HardwareKind.Cpu => s.Kind is SensorKind.Power or SensorKind.Clock or SensorKind.Temperature or SensorKind.Voltage,
        HardwareKind.GpuIntel => s.Kind is SensorKind.Power,
        HardwareKind.SuperIO or HardwareKind.EmbeddedController or HardwareKind.Motherboard => true,
        _ => false,
    };

    private static string SkipNote(List<string> skipped)
    {
        if (skipped.Count == 0) return "";
        var sb = new StringBuilder("; skipped ");
        sb.AppendJoin(", ", skipped.Take(3));
        if (skipped.Count > 3) sb.Append(CultureInfo.InvariantCulture, $" and {skipped.Count - 3} more");
        return sb.ToString();
    }
}
