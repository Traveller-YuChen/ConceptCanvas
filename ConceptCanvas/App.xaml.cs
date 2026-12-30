using ConceptCanvas.ResourceManagement;
using System.Windows;
using System.Windows.Threading;

namespace ConceptCanvas;

public partial class App : Application
{
    private bool _exiting, _exitingBeforeStartup;
    private Mutex? _instance;
    internal string InstanceName { get; init; } = @"Local\ConceptCanvas.Release";

    internal static bool EnterSession(string name, out Mutex? handle)
    {
#if DEBUG
        handle = null;
        return true;
#else
        // Keep the handle alive through shutdown. Windows drops it on process exit.
        handle = new Mutex(false, name, out bool first);
        if (!first) { handle.Dispose(); handle = null; }
        return first;
#endif
    }
    private readonly DispatcherTimer _maintenance = new(DispatcherPriority.ApplicationIdle);

    protected override void OnStartup(StartupEventArgs e)
    {
        if (!EnterSession(InstanceName, out _instance))
        {
            _exitingBeforeStartup = true;
            MessageBox.Show("ConceptCanvas 已在运行，请切换到已打开的窗口。", "ConceptCanvas",
                MessageBoxButton.OK, MessageBoxImage.Information);
            Shutdown();
            return;
        }
        StartupUri = new Uri("Shell/MainWindow.xaml", UriKind.Relative);
        base.OnStartup(e);
        _maintenance.Tick += CheckJobs;
        _maintenance.Interval = TimeSpan.FromSeconds(2);
        _maintenance.Start();
    }

    private async void CheckJobs(object? sender, EventArgs e)
    {
        _maintenance.Stop();
        try { await ResourceManager.Shared.CheckScheduleAsync(DateTime.Now); }
        catch (Exception ex) { System.Diagnostics.Trace.TraceError(ex.ToString()); }
        if (_exiting) return;
        _maintenance.Interval = TimeSpan.FromMinutes(1);
        _maintenance.Start();
    }

    protected override void OnExit(ExitEventArgs e)
    {
        _maintenance.Stop();
        _exiting = true;
        if (!_exitingBeforeStartup) ResourceManager.Shared.StopMaintenance();
        _instance?.Dispose();
        base.OnExit(e);
    }
}
