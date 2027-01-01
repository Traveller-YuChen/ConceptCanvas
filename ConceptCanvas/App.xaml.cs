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
        if (AppContext.TryGetSwitch("ConceptCanvas.Portable", out bool portable) && portable)
        {
            try
            {
                string data = System.IO.Path.Combine(AppContext.BaseDirectory, "Data");
                System.IO.Directory.CreateDirectory(data);
                using var probe = new System.IO.FileStream(System.IO.Path.Combine(data, System.IO.Path.GetRandomFileName()),
                    System.IO.FileMode.CreateNew, System.IO.FileAccess.Write, System.IO.FileShare.None,
                    4096, System.IO.FileOptions.DeleteOnClose);
            }
            catch (Exception ex) when (ex is System.IO.IOException or UnauthorizedAccessException)
            {
                _exitingBeforeStartup = true;
                MessageBox.Show("无法写入程序旁的 Data 目录。请把整个压缩包解压到可写文件夹后再启动。\n\n" + ex.Message,
                    "概念画布 · 便携版", MessageBoxButton.OK, MessageBoxImage.Warning);
                Shutdown();
                return;
            }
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
