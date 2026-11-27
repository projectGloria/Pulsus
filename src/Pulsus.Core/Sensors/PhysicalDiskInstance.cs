using System.Globalization;

namespace Pulsus.Core.Sensors;

/// <summary>
/// One instance of the Windows "PhysicalDisk" performance counter category. Windows names them
/// "&lt;disk number&gt; &lt;volumes&gt;", e.g. "0 C: D:" or just "1" for a disk without drive letters.
/// </summary>
public sealed record PhysicalDiskInstance(string InstanceName, int DiskNumber, IReadOnlyList<string> Volumes)
{
    /// <summary>
    /// Same sensor names LHM gives its storage nodes, so the existing selector rules pick PDH disks up
    /// unchanged and a later elevated run (with LHM storage) lands on the same metrics.
    /// </summary>
    public const string ActivitySensor = "Total Activity";
    public const string ReadSensor = "Read Rate";
    public const string WriteSensor = "Write Rate";
    public const string UsedSpaceSensor = "Used Space";

    public string HardwareId => $"/pdh/physicaldisk/{DiskNumber.ToString(CultureInfo.InvariantCulture)}";

    /// <summary>Null for "_Total" and anything not in the documented shape.</summary>
    public static PhysicalDiskInstance? Parse(string instanceName)
    {
        string[] parts = instanceName.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length == 0 || !int.TryParse(parts[0], NumberStyles.None, CultureInfo.InvariantCulture, out int number))
            return null;
        // Mounted-folder volumes have no letter and are left out; only "X:" entries are drive letters.
        string[] volumes = parts.Skip(1).Where(p => p.Length == 2 && char.IsAsciiLetter(p[0]) && p[1] == ':').ToArray();
        return new PhysicalDiskInstance(instanceName, number, volumes);
    }

    /// <summary>"CT500P3PSSD8 (C:, D:)"; the model falls back to "Disk n" when WMI could not name it.</summary>
    public string DisplayName(string? model)
    {
        string name = string.IsNullOrWhiteSpace(model) ? $"Disk {DiskNumber.ToString(CultureInfo.InvariantCulture)}" : model.Trim();
        return Volumes.Count == 0 ? name : $"{name} ({string.Join(", ", Volumes)})";
    }
}
