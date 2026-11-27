using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Pulsus.Core.Metrics;

namespace Pulsus.App.ViewModels;

/// <summary>
/// One device block on the widget (a CPU, a GPU, RAM, a network adapter...). What it contains depends on the
/// layout: the main view model builds a fresh set of sections whenever the layout changes, so the templates
/// only show what is there and never decide which metrics belong to which layout.
/// </summary>
public sealed partial class SectionViewModel : ObservableObject
{
    public SectionViewModel(string title, string shortTitle, IReadOnlyList<MetricTileViewModel> tiles)
    {
        Title = title;
        ShortTitle = shortTitle;
        Tiles = tiles;
    }

    /// <summary>Full device name, e.g. "NVIDIA GeForce RTX 3060 Laptop GPU".</summary>
    public string Title { get; }

    /// <summary>Compact layout heading, e.g. "GPU".</summary>
    public string ShortTitle { get; }

    public IReadOnlyList<MetricTileViewModel> Tiles { get; }

    /// <summary>Per-core loads, shown when expanded; empty when the layout has no room for them.</summary>
    public IReadOnlyList<MetricTileViewModel> CoreTiles { get; init; } = [];

    public bool HasCores => CoreTiles.Count > 0;

    [ObservableProperty]
    public partial bool IsExpanded { get; set; }

    /// <summary>False for a network adapter that is not the active one; it keeps its tiles but is collapsed.</summary>
    [ObservableProperty]
    public partial bool IsVisible { get; set; } = true;

    /// <summary>Only the CPU section tracks turbo; for everything else the chip never shows.</summary>
    public bool TracksTurbo { get; init; }

    [ObservableProperty]
    public partial TurboState Turbo { get; set; }

    /// <summary>Set for GPU sections when the layout offers pinning; null hides the pin button.</summary>
    public IRelayCommand? PinCommand { get; init; }

    [ObservableProperty]
    public partial bool IsPinned { get; set; }

    /// <summary>LHM network hardware id, for matching against the active adapter; null for other devices.</summary>
    public string? NetworkId { get; init; }

    public IEnumerable<MetricTileViewModel> AllTiles => Tiles.Concat(CoreTiles);
}
