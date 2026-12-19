using System.Windows;
using System.Windows.Threading;
using UnruhTime.Core;
using UnruhTime.App.Shell;

namespace UnruhTime.App;

public partial class App : Application
{
    private const string InstanceName = "UnruhTime.SingleInstance";
    private const string ActivateEventName = "UnruhTime.Activate";

    private Mutex? _instanceMutex;
    private EventWaitHandle? _activateEvent;
    private AppShell? _shell;
    private string[] _args = [];
    private bool _ownsMutex;

    protected override void OnStartup(StartupEventArgs e)
    {
        _args = e.Args;
        // Single instance: a second start brings the running window to the front and exits.
        _instanceMutex = new Mutex(initiallyOwned: true, InstanceName, out var isFirst);
        _ownsMutex = isFirst;
        if (!isFirst)
        {
            if (EventWaitHandle.TryOpenExisting(ActivateEventName, out var existing))
            {
                existing.Set();
            }

            Shutdown();
            return;
        }

        _activateEvent = new EventWaitHandle(false, EventResetMode.AutoReset, ActivateEventName);
        ListenForActivation(_activateEvent);

        DispatcherUnhandledException += OnUnhandledException;
        base.OnStartup(e);
        Themes.ContrastTheme.Apply(this);

        UnruhApp core;
        try
        {
            core = new UnruhApp(DatabasePathFromArgs(e.Args));
        }
        catch (Exception ex) when (ex is UnruhException or IOException or Microsoft.Data.Sqlite.SqliteException)
        {
            MessageBox.Show($"The database could not be opened:\n\n{ex.Message}", "Unruh Time", MessageBoxButton.OK, MessageBoxImage.Error);
            Shutdown(1);
            return;
        }

        _shell = new AppShell(core);
        MainWindow = _shell.MainWindow;
        _shell.Start(showMain: !e.Args.Contains("--minimized"));
    }

    protected override void OnExit(ExitEventArgs e)
    {
        var restart = _shell?.RestartRequested == true;
        _shell?.Dispose();
        _activateEvent?.Dispose();
        if (_ownsMutex)
        {
            _instanceMutex?.ReleaseMutex(); // released first, so a restarted instance is the first one
        }

        _instanceMutex?.Dispose();

        if (restart && Environment.ProcessPath is { } exe)
        {
            var info = new System.Diagnostics.ProcessStartInfo(exe) { UseShellExecute = false };
            foreach (var arg in _args.Where(a => a != "--minimized"))
            {
                info.ArgumentList.Add(arg);
            }

            System.Diagnostics.Process.Start(info);
        }

        base.OnExit(e);
    }

    /// <summary>"--db &lt;path&gt;" on the command line overrides the database location (useful for testing).</summary>
    private static string? DatabasePathFromArgs(string[] args)
    {
        var i = Array.IndexOf(args, "--db");
        return i >= 0 && i + 1 < args.Length ? args[i + 1] : null;
    }

    private void ListenForActivation(EventWaitHandle handle)
    {
        var thread = new Thread(() =>
        {
            while (handle.WaitOne())
            {
                Dispatcher.BeginInvoke(() => _shell?.ShowMainWindow());
            }
        })
        {
            IsBackground = true,
            Name = "UnruhTime activation listener",
        };
        thread.Start();
    }

    private void OnUnhandledException(object sender, DispatcherUnhandledExceptionEventArgs e)
    {
        if (e.Exception is UnruhException)
        {
            MessageBox.Show(e.Exception.Message, "Unruh Time", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
        else
        {
            MessageBox.Show($"Unexpected error:\n\n{e.Exception}", "Unruh Time", MessageBoxButton.OK, MessageBoxImage.Error);
        }

        e.Handled = true;
    }
}
