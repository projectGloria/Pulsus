using System.IO;
using System.Runtime.InteropServices;

namespace Pulsus.App;

/// <summary>
/// Pulsus.exe is a WinExe, so it has no console of its own. When stdout is piped it already works;
/// when launched from an interactive shell we attach to the parent's console instead.
/// </summary>
internal static class ConsoleOutput
{
    private const int AttachParentProcess = -1;

    public static void Write(string text)
    {
        if (!Console.IsOutputRedirected && !AttachConsole(AttachParentProcess))
            return;

        using var stdout = new StreamWriter(Console.OpenStandardOutput()) { AutoFlush = true };
        stdout.Write(text);
    }

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool AttachConsole(int dwProcessId);
}
