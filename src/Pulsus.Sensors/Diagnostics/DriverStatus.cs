using System.Management;
using System.Runtime.InteropServices;
using System.Security.Principal;
using Microsoft.Win32;
using Microsoft.Win32.SafeHandles;

namespace Pulsus.Sensors.Diagnostics;

/// <summary>
/// Why CPU temperature/power might be missing. LibreHardwareMonitorLib 0.9.5+ no longer ships WinRing0;
/// it reads MSRs and the EC through the separately installed PawnIO driver. Without PawnIO, or without
/// admin rights to open it, LHM silently returns no CPU temp/power sensors, so we detect each cause ourselves.
/// </summary>
public sealed record DriverStatus(
    bool IsElevated,
    bool PawnIoInstalled,
    string? PawnIoVersion,
    bool PawnIoDeviceOpened,
    bool? MemoryIntegrityRunning)
{
    // LHM looks the driver up the same way: the PawnIO installer's uninstall key and this device path.
    private const string PawnIoUninstallKey = @"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall\PawnIO";
    private const string PawnIoDevicePath = @"\\?\GLOBALROOT\Device\PawnIO";

    /// <summary>True when ring0-backed sensors (CPU package temp, power, voltages) can work.</summary>
    public bool Ring0Available => PawnIoInstalled && PawnIoDeviceOpened;

    /// <summary>One actionable sentence for the degraded-mode banner, or null when nothing is missing.</summary>
    public string? Problem =>
        !PawnIoInstalled ? "CPU temperature and power need the PawnIO driver, which is not installed. Install PawnIO from pawnio.eu, then restart Pulsus as administrator."
        : !IsElevated ? "CPU temperature and power need administrator rights. Restart Pulsus as administrator, or enable \"Start with Windows (elevated)\"."
        : !PawnIoDeviceOpened ? "PawnIO is installed but its driver could not be opened. Reboot after installing it; if Memory Integrity or an anti-cheat blocks it, check Windows Security > Device security."
        : null;

    public static DriverStatus Detect()
    {
        bool elevated = new WindowsPrincipal(WindowsIdentity.GetCurrent()).IsInRole(WindowsBuiltInRole.Administrator);
        (bool installed, string? version) = ReadPawnIoInstall();
        bool opened = elevated && installed && TryOpenDevice();
        return new DriverStatus(elevated, installed, version, opened, ReadMemoryIntegrity());
    }

    private static (bool, string?) ReadPawnIoInstall()
    {
        try
        {
            using RegistryKey? key = Registry.LocalMachine.OpenSubKey(PawnIoUninstallKey);
            return key is null ? (false, null) : (true, key.GetValue("DisplayVersion") as string);
        }
        catch (Exception)
        {
            return (false, null);
        }
    }

    private static bool TryOpenDevice()
    {
        using SafeFileHandle handle = CreateFileW(PawnIoDevicePath, GenericRead | GenericWrite, 0, IntPtr.Zero, OpenExisting, 0, IntPtr.Zero);
        return !handle.IsInvalid;
    }

    /// <summary>HVCI ("Memory Integrity") is reported as service 2 in Win32_DeviceGuard.SecurityServicesRunning. Null when unknown.</summary>
    private static bool? ReadMemoryIntegrity()
    {
        try
        {
            using var searcher = new ManagementObjectSearcher(@"root\Microsoft\Windows\DeviceGuard", "SELECT SecurityServicesRunning FROM Win32_DeviceGuard");
            foreach (ManagementBaseObject obj in searcher.Get())
            {
                using (obj)
                {
                    if (obj["SecurityServicesRunning"] is uint[] running)
                        return running.Contains(2u);
                }
            }
        }
        catch (Exception)
        {
            // WMI namespace missing on some SKUs; treat as unknown rather than guessing.
        }
        return null;
    }

    private const uint GenericRead = 0x80000000;
    private const uint GenericWrite = 0x40000000;
    private const uint OpenExisting = 3;

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern SafeFileHandle CreateFileW(string lpFileName, uint dwDesiredAccess, uint dwShareMode,
        IntPtr lpSecurityAttributes, uint dwCreationDisposition, uint dwFlagsAndAttributes, IntPtr hTemplateFile);
}
