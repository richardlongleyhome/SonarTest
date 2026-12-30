using System.IO;
using System.Windows;
using System.Windows.Threading;

namespace Sonar.Viewer;

/// <summary>Starts the app, and deals with any error that nothing else has handled.</summary>
public partial class App : Application
{
    private readonly HashSet<string> _seen = [];
    private bool _showing;

    protected override void OnStartup(StartupEventArgs e)
    {
        DispatcherUnhandledException += OnUnhandled;
        // These two cannot be recovered from here, but the log will say what happened.
        AppDomain.CurrentDomain.UnhandledException += (_, x) => Log(x.ExceptionObject);
        TaskScheduler.UnobservedTaskException += (_, x) => Log(x.Exception);
        base.OnStartup(e);
    }

    private void OnUnhandled(object sender, DispatcherUnhandledExceptionEventArgs e)
    {
        e.Handled = true;
        // An error while drawing can repeat many times a second, so each is only logged and shown once.
        string where = e.Exception.StackTrace?.Split('\n')[0] ?? "";
        if (!_seen.Add(e.Exception.GetType() + where)) return;
        bool logged = Log(e.Exception);
        // A message cannot open in the middle of drawing, which may be where this happened.
        Dispatcher.BeginInvoke(() => Tell(logged));
    }

    private void Tell(bool logged)
    {
        if (_showing) return; // the app keeps running behind a message, so another error can arrive
        _showing = true;
        bool running = MainWindow?.IsLoaded == true;
        MessageBox.Show("Something went wrong." + (running ? " You can carry on, but if it keeps happening, reopen the app." : " The app could not start.")
            + (logged ? "\n\nThe details are in errors.log, in the data folder." : ""), "Sonar simulation", MessageBoxButton.OK, MessageBoxImage.Error);
        _showing = false;
        if (!running) Shutdown(1);
    }

    private static bool Log(object error)
    {
        try
        {
            File.AppendAllText(new Workspace().ErrorLog, $"{DateTime.Now:yyyy-MM-dd HH:mm:ss} {error}{Environment.NewLine}{Environment.NewLine}");
            return true;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return false; } // nowhere left to report it
    }
}
