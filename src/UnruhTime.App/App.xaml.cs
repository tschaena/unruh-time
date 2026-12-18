using System.Windows;
using System.Windows.Threading;
using UnruhTime.Core;
using UnruhTime.App.ViewModels;
using UnruhTime.App.Views;

namespace UnruhTime.App;

public partial class App : Application
{
    private const string InstanceName = "UnruhTime.SingleInstance";
    private const string ActivateEventName = "UnruhTime.Activate";

    private Mutex? _instanceMutex;
    private EventWaitHandle? _activateEvent;

    protected override void OnStartup(StartupEventArgs e)
    {
        // Single instance: a second start brings the running window to the front and exits.
        _instanceMutex = new Mutex(initiallyOwned: true, InstanceName, out var isFirst);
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

        var window = new MainWindow { DataContext = new MainViewModel(core) };
        MainWindow = window;
        window.Show();
    }

    protected override void OnExit(ExitEventArgs e)
    {
        _activateEvent?.Dispose();
        _instanceMutex?.Dispose();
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
                Dispatcher.BeginInvoke(() =>
                {
                    if (MainWindow is not { } w)
                    {
                        return;
                    }

                    w.Show();
                    if (w.WindowState == WindowState.Minimized)
                    {
                        w.WindowState = WindowState.Normal;
                    }

                    w.Activate();
                });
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
