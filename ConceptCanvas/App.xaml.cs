using ConceptCanvas.ResourceManagement;
using System.Windows;
using System.Windows.Threading;

namespace ConceptCanvas;

public partial class App : Application
{
    private bool _exiting;
    private readonly DispatcherTimer _maintenance = new(DispatcherPriority.ApplicationIdle);

    protected override void OnStartup(StartupEventArgs e)
    {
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
        ResourceManager.Shared.StopMaintenance();
        base.OnExit(e);
    }
}
