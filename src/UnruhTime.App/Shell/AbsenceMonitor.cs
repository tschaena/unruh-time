using System.Runtime.InteropServices;
using System.Windows.Threading;
using Microsoft.Win32;
using UnruhTime.Core;

namespace UnruhTime.App.Shell;

/// <summary>
/// Polls the Windows idle time (no keyboard or mouse input) while a task runs and raises
/// <see cref="AbsenceDetected"/> when the user comes back. Also writes the heartbeat that lets the
/// next start notice a period in which the app was not running.
/// </summary>
public sealed partial class AbsenceMonitor : IDisposable
{
    private static readonly TimeSpan HeartbeatInterval = TimeSpan.FromMinutes(1);

    private readonly UnruhApp _app;
    private readonly AbsenceTracker _tracker = new();
    private readonly DispatcherTimer _timer;
    private DateTimeOffset _lastHeartbeat = DateTimeOffset.MinValue;

    public AbsenceMonitor(UnruhApp app)
    {
        _app = app;
        _timer = new DispatcherTimer(TimeSpan.FromSeconds(5), DispatcherPriority.Background, (_, _) => Check(), Dispatcher.CurrentDispatcher);
        SystemEvents.SessionSwitch += OnSessionSwitch;
        SystemEvents.PowerModeChanged += OnPowerModeChanged;
    }

    public event EventHandler<Absence>? AbsenceDetected;

    /// <summary>True while the user is away.</summary>
    public bool IsAway => _tracker.IsAway;

    public void Start()
    {
        _timer.Start();
        Check();
    }

    public void Check()
    {
        if (!_app.Absence.Enabled)
        {
            _tracker.Reset();
            return;
        }

        _tracker.Threshold = _app.Absence.Threshold;
        var now = _app.Clock.GetUtcNow();
        var running = _app.Tracking.GetRunning();
        var absence = _tracker.Observe(
            now,
            IdleTime(),
            running is null ? null : (running.Task.Id, running.Task.Name, running.Slice.Start));

        if (running is not null && !_tracker.IsAway && now - _lastHeartbeat >= HeartbeatInterval)
        {
            _app.Absence.Heartbeat();
            _lastHeartbeat = now;
        }

        if (absence is not null)
        {
            _app.Absence.Heartbeat();
            _lastHeartbeat = now;
            AbsenceDetected?.Invoke(this, absence);
        }
    }

    /// <summary>Writes the heartbeat now (e.g. on exit, so the next start measures from here).</summary>
    public void HeartbeatNow()
    {
        if (_app.Tracking.GetRunning() is not null && !_tracker.IsAway)
        {
            _app.Absence.Heartbeat();
        }
    }

    public void Dispose()
    {
        _timer.Stop();
        SystemEvents.SessionSwitch -= OnSessionSwitch;
        SystemEvents.PowerModeChanged -= OnPowerModeChanged;
    }

    /// <summary>
    /// Lock / unlock (also switching users): the whole locked time counts as absence once it reaches
    /// the threshold, even if the mouse was moved on the lock screen meanwhile.
    /// </summary>
    private void OnSessionSwitch(object sender, SessionSwitchEventArgs e)
    {
        var at = _app.Clock.GetUtcNow(); // SystemEvents may call on another thread: take the time now
        switch (e.Reason)
        {
            case SessionSwitchReason.SessionLock or SessionSwitchReason.ConsoleDisconnect:
                _timer.Dispatcher.BeginInvoke(() => OnLocked(at));
                break;
            case SessionSwitchReason.SessionUnlock or SessionSwitchReason.ConsoleConnect or SessionSwitchReason.SessionLogon:
                _timer.Dispatcher.BeginInvoke(() => OnUnlocked(at));
                break;
        }
    }

    private void OnLocked(DateTimeOffset at)
    {
        if (_app.Absence.Enabled)
        {
            _tracker.Threshold = _app.Absence.Threshold;
            _tracker.Locked(at, _app.Tracking.GetRunning()?.Task.Id);
        }
    }

    private void OnUnlocked(DateTimeOffset at)
    {
        if (!_app.Absence.Enabled)
        {
            return;
        }

        _tracker.Threshold = _app.Absence.Threshold;
        var running = _app.Tracking.GetRunning();
        if (_tracker.Unlocked(at, running is null ? null : (running.Task.Id, running.Task.Name, running.Slice.Start)) is { } absence)
        {
            _app.Absence.Heartbeat();
            _lastHeartbeat = at;
            AbsenceDetected?.Invoke(this, absence);
        }
        else
        {
            Check();
        }
    }

    private void OnPowerModeChanged(object sender, PowerModeChangedEventArgs e)
    {
        if (e.Mode == PowerModes.Resume)
        {
            _timer.Dispatcher.BeginInvoke(Check);
        }
    }

    /// <summary>Time since the last keyboard or mouse input in this session (includes time asleep).</summary>
    private static TimeSpan IdleTime()
    {
        var info = new LastInputInfo { Size = (uint)Marshal.SizeOf<LastInputInfo>() };
        if (!GetLastInputInfo(ref info))
        {
            return TimeSpan.Zero;
        }

        var idleMs = unchecked((uint)Environment.TickCount - info.Time); // wraps every 49.7 days
        return TimeSpan.FromMilliseconds(idleMs);
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct LastInputInfo
    {
        public uint Size;
        public uint Time;
    }

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool GetLastInputInfo(ref LastInputInfo info);
}
