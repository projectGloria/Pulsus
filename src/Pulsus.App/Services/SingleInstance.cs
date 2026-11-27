using System.Runtime.InteropServices;

namespace Pulsus.App.Services;

/// <summary>
/// One widget per user session. A second launch (Start menu, autostart racing a manual start) signals
/// the first instance to come forward and then exits, instead of opening a second LHM driver session.
/// </summary>
public sealed class SingleInstance : IDisposable
{
    // Local\ = per logon session, so two users on one PC each get their own widget.
    private const string MutexName = @"Local\Pulsus";
    private const string ActivateEventName = @"Local\Pulsus.Activate";

    private readonly Mutex _mutex;
    private readonly EventWaitHandle _activate;
    private RegisteredWaitHandle? _registration;

    private SingleInstance(Mutex mutex, EventWaitHandle activate)
    {
        _mutex = mutex;
        _activate = activate;
    }

    /// <summary>Returns the instance guard, or null after signalling the already-running instance.</summary>
    public static SingleInstance? TryAcquire()
    {
        var mutex = new Mutex(initiallyOwned: true, MutexName, out bool createdNew);
        var activate = new EventWaitHandle(false, EventResetMode.AutoReset, ActivateEventName);
        if (createdNew)
            return new SingleInstance(mutex, activate);

        // Windows only lets the foreground process hand focus on; we are it right now, the first instance is not.
        AllowSetForegroundWindow(AsfwAny);
        activate.Set();
        activate.Dispose();
        mutex.Dispose();
        return null;
    }

    /// <summary>Invokes <paramref name="onActivate"/> on a thread-pool thread whenever another launch asks.</summary>
    public void ListenForActivation(Action onActivate) =>
        _registration = ThreadPool.RegisterWaitForSingleObject(_activate, (_, _) => onActivate(), null, Timeout.Infinite, executeOnlyOnce: false);

    public void Dispose()
    {
        _registration?.Unregister(null);
        _activate.Dispose();
        _mutex.ReleaseMutex();
        _mutex.Dispose();
    }

    private const int AsfwAny = -1;

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool AllowSetForegroundWindow(int dwProcessId);
}
