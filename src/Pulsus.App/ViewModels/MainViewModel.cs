using System.Collections.ObjectModel;
using System.IO;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Pulsus.App.Services;
using Pulsus.Core.Metrics;
using Pulsus.Core.Sensors;
using Pulsus.Core.Settings;
using Serilog;

namespace Pulsus.App.ViewModels;

public sealed partial class MainViewModel : ObservableObject, IMetricSink
{
    /// <summary>One minute of history at the default 1 s poll.</summary>
    public const int HistoryLength = 60;

    private readonly PulsusSettings _settings;
    private readonly SettingsStore _store;
    private readonly NetworkRoutes _routes;
    private readonly ActiveAdapterPicker _picker = new();

    private MetricLayout? _layout;
    // One history per value slot, kept across layout switches so a sparkline doesn't restart empty.
    private RingBuffer<float>?[] _histories = [];
    // Flat list of what OnSnapshot updates; rebuilt with the sections so the per-tick loop allocates nothing.
    private readonly List<(SectionViewModel Section, MetricTileViewModel Tile)> _tiles = [];
    private readonly List<NetworkEntry> _networks = [];
    private readonly List<AdapterSample> _adapterSamples = [];
    private SectionViewModel? _cpuSection;
    private bool _coresExpanded;
    private long _uptimeMinute = -1;

    private sealed record NetworkEntry(SectionViewModel Section, string? InterfaceId, int UpSlot, int DownSlot);

    public MainViewModel(PulsusSettings settings, SettingsStore store, NetworkRoutes routes)
    {
        _settings = settings;
        _store = store;
        _routes = routes;
        Layout = settings.Layout;
    }

    public ObservableCollection<SectionViewModel> Sections { get; } = [];

    [ObservableProperty]
    public partial WidgetLayout Layout { get; set; }

    [ObservableProperty]
    public partial bool IsDemo { get; private set; }

    /// <summary>Why readings are missing (driver, permissions), or null when everything that exists is readable.</summary>
    [ObservableProperty]
    public partial string? Notice { get; private set; } = "Reading sensors…";

    /// <summary>Time since Windows booted, from the system tick count rather than a sensor.</summary>
    [ObservableProperty]
    public partial string Uptime { get; private set; } = "";

    private string? _degradedReason;

    public void OnSensorsReady(MetricLayout layout, bool isDemo, string? degradedReason)
    {
        _layout = layout;
        IsDemo = isDemo;
        _degradedReason = degradedReason;
        _histories = new RingBuffer<float>?[layout.ValueCount];
        for (int i = 0; i < _histories.Length; i++)
            if (i >= layout.Slots.Count || layout.HasSensor(i))
                _histories[i] = new RingBuffer<float>(HistoryLength);
        BuildSections();
    }

    public void OnSnapshot(MetricSnapshot snapshot)
    {
        if (_layout is null)
            return;
        float[] values = snapshot.Values;
        for (int i = 0; i < _histories.Length; i++)
            _histories[i]?.Add(values[i]);

        if (_networks.Count > 0)
            PickActiveAdapter(values);
        if (_cpuSection is not null)
            _cpuSection.Turbo = snapshot.Turbo;
        foreach ((SectionViewModel section, MetricTileViewModel tile) in _tiles)
            if (section.IsVisible)
                tile.Update(values[tile.Slot]);
        UpdateUptime();
    }

    public void OnSensorsFailed(string message) => Notice = message;

    [RelayCommand]
    private void CycleLayout() => Layout = Layout switch
    {
        WidgetLayout.Compact => WidgetLayout.Standard,
        WidgetLayout.Standard => WidgetLayout.Detailed,
        _ => WidgetLayout.Compact,
    };

    partial void OnLayoutChanged(WidgetLayout value)
    {
        if (_settings.Layout != value)
        {
            _settings.Layout = value;
            SaveSettings();
        }
        if (_layout is not null)
            BuildSections();
    }

    private void TogglePin(string gpuId)
    {
        _settings.PinnedGpuId = _settings.PinnedGpuId == gpuId ? null : gpuId;
        SaveSettings();
        BuildSections();
    }

    private void SaveSettings()
    {
        try
        {
            _store.Save(_settings);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // The widget keeps working with the in-memory value; only persistence is lost.
            Log.Warning(ex, "Saving settings failed");
        }
    }

    private void BuildSections()
    {
        MetricLayout layout = _layout!;
        Sections.Clear();
        _tiles.Clear();
        _networks.Clear();
        _cpuSection = null;
        // A fresh picker: hidden adapters of the previous build were not tracked, so their streaks mean nothing.
        _picker.Reset();

        WidgetLayout mode = Layout;
        bool compact = mode == WidgetLayout.Compact;
        bool detailed = mode == WidgetLayout.Detailed;
        List<HardwareDescriptor> devices = SensorSelector.Devices(layout.Catalog).ToList();

        if (layout.FirstCpu is { } cpu)
        {
            List<MetricTileViewModel> tiles = Tiles(cpu, compact
                ? [(MetricKind.CpuTemperature, "Temp"), (MetricKind.CpuLoad, "Load")]
                : detailed
                    ? [(MetricKind.CpuTemperature, "Temp"), (MetricKind.CpuHottestCore, "Hottest"), (MetricKind.CpuLoad, "Load"),
                       (MetricKind.CpuClock, "Clock"), (MetricKind.CpuPower, "Power"), (MetricKind.CpuVoltage, "Voltage"),
                       (MetricKind.CpuFan, "Fan")]
                    : [(MetricKind.CpuTemperature, "Temp"), (MetricKind.CpuLoad, "Load"), (MetricKind.CpuClock, "Clock"),
                       (MetricKind.CpuPower, "Power")],
                spark: !compact);
            List<MetricTileViewModel> cores = detailed ? CoreTiles(layout) : [];
            var section = new SectionViewModel(cpu.Name, "CPU", tiles)
            {
                CoreTiles = cores,
                TracksTurbo = !compact,
                IsExpanded = _coresExpanded,
            };
            section.PropertyChanged += (_, e) =>
            {
                if (e.PropertyName == nameof(SectionViewModel.IsExpanded))
                    _coresExpanded = section.IsExpanded;
            };
            if (Add(section))
                _cpuSection = section.TracksTurbo ? section : null;
        }

        HardwareDescriptor? primaryGpu = layout.PrimaryGpu(_settings.PinnedGpuId);
        foreach (HardwareDescriptor gpu in devices.Where(d => d.Kind.IsGpu()))
        {
            if (!detailed && gpu != primaryGpu)
                continue;
            List<MetricTileViewModel> tiles = Tiles(gpu, compact
                ? [(MetricKind.GpuTemperature, "Temp"), (MetricKind.GpuLoad, "Load")]
                : detailed
                    ? [(MetricKind.GpuTemperature, "Temp"), (MetricKind.GpuHotspot, "Hotspot"), (MetricKind.GpuLoad, "Load"),
                       (MetricKind.GpuClock, "Clock"), (MetricKind.GpuPower, "Power"), (MetricKind.GpuMemoryUsed, "VRAM"),
                       (MetricKind.GpuFan, "Fan")]
                    : [(MetricKind.GpuTemperature, "Temp"), (MetricKind.GpuHotspot, "Hotspot"), (MetricKind.GpuLoad, "Load"),
                       (MetricKind.GpuPower, "Power")],
                spark: !compact);
            string id = gpu.Id;
            Add(new SectionViewModel(gpu.Name, "GPU", tiles)
            {
                PinCommand = detailed ? new RelayCommand(() => TogglePin(id)) : null,
                IsPinned = _settings.PinnedGpuId == id,
            });
        }

        foreach (HardwareDescriptor ram in devices.Where(d => d.Kind == HardwareKind.Memory))
        {
            Add(new SectionViewModel("Memory", "RAM", Tiles(ram, compact
                ? [(MetricKind.RamLoad, "Load")]
                : detailed
                    ? [(MetricKind.RamLoad, "Load"), (MetricKind.RamUsed, "Used"), (MetricKind.RamAvailable, "Free")]
                    : [(MetricKind.RamLoad, "Load"), (MetricKind.RamUsed, "Used")],
                spark: !compact)));
        }

        if (!compact)
        {
            foreach (HardwareDescriptor nic in devices.Where(d => d.Kind == HardwareKind.Network))
                AddNetwork(layout, nic);

            if (detailed)
                foreach (HardwareDescriptor disk in devices.Where(d => d.Kind == HardwareKind.Storage))
                    Add(new SectionViewModel(disk.Name, "Disk", Tiles(disk,
                        [(MetricKind.DiskActivity, "Active"), (MetricKind.DiskRead, "Read"), (MetricKind.DiskWrite, "Write"),
                         (MetricKind.DiskTemperature, "Temp"), (MetricKind.DiskUsedSpace, "Used")], spark: true)));

            foreach (HardwareDescriptor battery in devices.Where(d => d.Kind == HardwareKind.Battery))
                Add(new SectionViewModel("Battery", "Battery", Tiles(battery,
                    [(MetricKind.BatteryCharge, "Charge"), (MetricKind.BatteryRate, "Rate")], spark: false)));
        }

        Notice = Sections.Count == 0
            ? _degradedReason ?? "No sensors were found."
            : _degradedReason;
        _uptimeMinute = -1;
        UpdateUptime();
    }

    /// <summary>Adds the section unless none of its metrics has a sensor: a row of dashes tells the user nothing.</summary>
    private bool Add(SectionViewModel section)
    {
        if (section.Tiles.Count == 0)
            return false;
        Sections.Add(section);
        foreach (MetricTileViewModel tile in section.Tiles)
            _tiles.Add((section, tile));
        foreach (MetricTileViewModel tile in section.CoreTiles)
            _tiles.Add((section, tile));
        return true;
    }

    private void AddNetwork(MetricLayout layout, HardwareDescriptor nic)
    {
        int down = layout.IndexOf(MetricKind.NetDownload, nic.Id);
        int up = layout.IndexOf(MetricKind.NetUpload, nic.Id);
        List<MetricTileViewModel> tiles = Tiles(nic, [(MetricKind.NetDownload, "Down"), (MetricKind.NetUpload, "Up")], spark: true);
        var section = new SectionViewModel(nic.Name, "Net", tiles) { NetworkId = nic.Id, IsVisible = false };
        if (Add(section))
            _networks.Add(new NetworkEntry(section, ActiveAdapterPicker.InterfaceIdOf(nic.Id),
                layout.HasSensor(up) ? up : -1, layout.HasSensor(down) ? down : -1));
    }

    private void PickActiveAdapter(float[] values)
    {
        _adapterSamples.Clear();
        foreach (NetworkEntry n in _networks)
        {
            float up = n.UpSlot >= 0 ? values[n.UpSlot] : float.NaN;
            float down = n.DownSlot >= 0 ? values[n.DownSlot] : float.NaN;
            float total = (float.IsFinite(up) ? up : 0) + (float.IsFinite(down) ? down : 0);
            bool routable = n.InterfaceId is not null && _routes.HasDefaultRoute(n.InterfaceId);
            _adapterSamples.Add(new AdapterSample(n.Section.NetworkId!, routable, total));
        }
        string? active = _picker.Update(_adapterSamples);
        foreach (NetworkEntry n in _networks)
            n.Section.IsVisible = n.Section.NetworkId == active;
    }

    private List<MetricTileViewModel> Tiles(HardwareDescriptor device, (MetricKind Metric, string Label)[] metrics, bool spark)
    {
        MetricLayout layout = _layout!;
        var tiles = new List<MetricTileViewModel>();
        foreach ((MetricKind metric, string label) in metrics)
        {
            int slot = layout.IndexOf(metric, device.Id);
            if (!layout.HasSensor(slot))
                continue;
            ValueFormat format = FormatOf(metric);
            tiles.Add(new MetricTileViewModel(label, slot, format,
                ThresholdEvaluator.Resolve(metric, _settings.Thresholds),
                spark && HasSparkline(metric) ? _histories[slot] : null,
                format == ValueFormat.Percent ? 100 : double.NaN));
        }
        return tiles;
    }

    private List<MetricTileViewModel> CoreTiles(MetricLayout layout)
    {
        var tiles = new List<MetricTileViewModel>(layout.CoreLoads.Count);
        for (int i = 0; i < layout.CoreLoads.Count; i++)
        {
            int slot = layout.CoreLoadSlot(i);
            tiles.Add(new MetricTileViewModel($"Core {layout.CoreLoads[i].Core}", slot, ValueFormat.Percent,
                ThresholdEvaluator.Resolve(MetricKind.CpuLoad, _settings.Thresholds), _histories[slot], 100));
        }
        return tiles;
    }

    /// <summary>Sparklines go on the readings whose trend matters; a clock or a fan speed history is just noise.</summary>
    private static bool HasSparkline(MetricKind metric) => metric is
        MetricKind.CpuTemperature or MetricKind.CpuLoad or MetricKind.GpuTemperature or MetricKind.GpuLoad
        or MetricKind.RamLoad or MetricKind.NetDownload or MetricKind.NetUpload or MetricKind.DiskActivity;

    private static ValueFormat FormatOf(MetricKind metric) => metric switch
    {
        MetricKind.CpuTemperature or MetricKind.CpuHottestCore or MetricKind.GpuTemperature or MetricKind.GpuHotspot
            or MetricKind.DiskTemperature => ValueFormat.Degrees,
        MetricKind.CpuLoad or MetricKind.GpuLoad or MetricKind.RamLoad or MetricKind.DiskActivity
            or MetricKind.DiskUsedSpace or MetricKind.BatteryCharge => ValueFormat.Percent,
        MetricKind.CpuClock or MetricKind.CpuClockMax or MetricKind.GpuClock => ValueFormat.Megahertz,
        MetricKind.CpuPower or MetricKind.GpuPower => ValueFormat.Watts,
        MetricKind.BatteryRate => ValueFormat.SignedWatts,
        MetricKind.CpuVoltage => ValueFormat.Volts,
        MetricKind.CpuFan or MetricKind.GpuFan => ValueFormat.Rpm,
        MetricKind.GpuMemoryUsed or MetricKind.GpuMemoryTotal => ValueFormat.MegabytesAsGigabytes,
        MetricKind.RamUsed or MetricKind.RamAvailable => ValueFormat.Gigabytes,
        MetricKind.NetUpload or MetricKind.NetDownload or MetricKind.DiskRead or MetricKind.DiskWrite => ValueFormat.BytesPerSecond,
        _ => throw new ArgumentOutOfRangeException(nameof(metric), metric, "No display format for this metric"),
    };

    private void UpdateUptime()
    {
        long ms = Environment.TickCount64;
        long minute = ms / 60_000;
        if (minute == _uptimeMinute)
            return;
        _uptimeMinute = minute;
        Uptime = "Up " + ValueFormat.Uptime(TimeSpan.FromMilliseconds(ms));
    }
}
