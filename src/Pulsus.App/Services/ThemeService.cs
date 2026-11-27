using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using Microsoft.Win32;
using Pulsus.Core.Settings;
using ThemeMode = Pulsus.Core.Settings.ThemeMode;
using Serilog;

namespace Pulsus.App.Services;

/// <summary>
/// Picks light or dark (from settings, or from Windows' app theme when set to System), swaps the brush
/// dictionary, and asks DWM for Mica behind attached windows. Falls back to the theme's opaque
/// WindowBackground when DWM has no Mica to give (Windows 10, builds before 22H2, or a refusal).
/// </summary>
public sealed class ThemeService : IDisposable
{
    private const string PersonalizeKey = @"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize";

    // Mica via DWMWA_SYSTEMBACKDROP_TYPE exists from build 22621 (Windows 11 22H2). 22000 only had an
    // undocumented attribute; not worth carrying for one release.
    private static readonly bool MicaSupported = Environment.OSVersion.Version.Build >= 22621;

    private readonly PulsusSettings _settings;
    private readonly Dispatcher _dispatcher;
    private readonly List<Window> _windows = [];
    private bool? _isLight;

    public ThemeService(PulsusSettings settings, Dispatcher dispatcher)
    {
        _settings = settings;
        _dispatcher = dispatcher;
        Apply();
        // A static event: it holds this service alive until Dispose unsubscribes.
        SystemEvents.UserPreferenceChanged += OnUserPreferenceChanged;
    }

    public bool IsLight => _isLight == true;

    /// <summary>Re-reads the setting (and Windows' theme for System) and applies it if it changed.</summary>
    public void Apply()
    {
        bool light = _settings.Theme switch
        {
            ThemeMode.Light => true,
            ThemeMode.Dark => false,
            _ => SystemUsesLightTheme(),
        };
        if (light == _isLight)
            return;
        _isLight = light;

        string name = light ? "Light" : "Dark";
        // Index 0 is reserved for the theme in App.xaml; DynamicResource lookups pick the new brushes up.
        Application.Current.Resources.MergedDictionaries[0] = new ResourceDictionary
        {
            Source = new Uri($"pack://application:,,,/Pulsus;component/Themes/{name}.xaml"),
        };
        foreach (Window window in _windows)
            ApplyFrame(window);
        Log.Information("Theme {Theme} (setting {Setting})", name, _settings.Theme);
    }

    /// <summary>Gives the window the current theme's frame and backdrop, now or once it has a handle.</summary>
    public void Attach(Window window)
    {
        _windows.Add(window);
        window.Closed += (_, _) => _windows.Remove(window);
        if (new WindowInteropHelper(window).Handle != IntPtr.Zero)
            ApplyFrame(window);
        else
            window.SourceInitialized += (_, _) => ApplyFrame(window);
    }

    public void Dispose() => SystemEvents.UserPreferenceChanged -= OnUserPreferenceChanged;

    // May arrive on SystemEvents' own thread; resources and windows belong to the UI thread.
    // Windows raises it for many unrelated changes, so Apply only acts when light/dark really flipped.
    private void OnUserPreferenceChanged(object? sender, UserPreferenceChangedEventArgs e)
    {
        if (e.Category is UserPreferenceCategory.General or UserPreferenceCategory.Color)
            _dispatcher.BeginInvoke(Apply);
    }

    private static bool SystemUsesLightTheme()
    {
        // Missing on Windows builds before the dark theme existed; those were all light.
        using RegistryKey? key = Registry.CurrentUser.OpenSubKey(PersonalizeKey);
        return key?.GetValue("AppsUseLightTheme") is not int value || value != 0;
    }

    private void ApplyFrame(Window window)
    {
        IntPtr hwnd = new WindowInteropHelper(window).Handle;
        if (hwnd == IntPtr.Zero)
            return;

        // Dark frame and dark Mica tint; without it Mica stays light whatever our brushes say.
        int dark = IsLight ? 0 : 1;
        _ = DwmSetWindowAttribute(hwnd, DwmwaUseImmersiveDarkMode, ref dark, sizeof(int));
        // Fails harmlessly on Windows 10, which has no rounded corners to ask for.
        int round = DwmwcpRound;
        _ = DwmSetWindowAttribute(hwnd, DwmwaWindowCornerPreference, ref round, sizeof(int));

        bool mica = false;
        if (MicaSupported && HwndSource.FromHwnd(hwnd) is { CompositionTarget: { } target })
        {
            // WPF clears the whole client area to this colour before drawing; it must be see-through for the
            // backdrop to show. The frame itself is extended over the client area by the window's WindowChrome.
            target.BackgroundColor = Colors.Transparent;
            int backdrop = DwmsbtMainWindow;
            int hr = DwmSetWindowAttribute(hwnd, DwmwaSystemBackdropType, ref backdrop, sizeof(int));
            mica = hr >= 0;
            if (!mica)
            {
                target.BackgroundColor = SystemColors.WindowColor;
                Log.Warning("DWM refused Mica (HRESULT 0x{Hr:X8}); using the opaque theme background", hr);
            }
        }

        if (mica)
            window.Background = Brushes.Transparent;
        else
            window.SetResourceReference(Control.BackgroundProperty, "WindowBackground");
    }

    private const int DwmwaUseImmersiveDarkMode = 20;
    private const int DwmwaWindowCornerPreference = 33;
    private const int DwmwaSystemBackdropType = 38;
    private const int DwmwcpRound = 2;
    private const int DwmsbtMainWindow = 2;

    [DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attribute, ref int value, int size);
}
