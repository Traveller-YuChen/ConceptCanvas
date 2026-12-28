using System.Windows;

namespace ConceptCanvas.ResourceManagement;

public partial class BatchImportWindow : Window
{
    private readonly ImportPlan _plan;
    private readonly CancellationTokenSource _stop = new();
    private bool _running;
    private readonly bool _scan;
    internal ImportBatch? Batch { get; private set; }
    internal string Storage => (string)Directories.SelectedItem;

    internal BatchImportWindow(ImportPlan plan, string[] folders, bool scan = false)
    {
        InitializeComponent();
        _plan = plan;
        _scan = scan;
        Heading.Text = $"已选择 {plan.Paths.Length} 项";
        bool project = plan.Project != null;
        Destination.Text = project ? $"项目引用位置  /{plan.Folder}    ·    全局存储位置" : "全局存储位置";
        if (project) Directories.Items.Add("images/Uncheck/自动创建批次");
        Directories.Items.Add("images");
        foreach (var path in folders) Directories.Items.Add(path);
        if (project) Directories.SelectedIndex = 0;
        else Directories.SelectedItem = plan.Folder;
        Start.IsEnabled = Directories.SelectedIndex >= 0;
        Progress.Text = "支持 PNG、JPEG 和 BMP。默认保留所选目录及下级结构，跳过目录链接与其他类型。";
        if (scan)
        {
            Title = Heading.Text = "手动扫描重复图片";
            Destination.Text = (plan.Project ?? "全局库") + " / " + plan.Folder;
            Directories.Visibility = Flatten.Visibility = Visibility.Collapsed;
            Progress.Text = "核对已登记的图片及下级目录，按完整内容校验值分组。不会删除或合并文件。";
            Start.Content = "开始扫描";
            Start.IsEnabled = true;
        }
        Closing += (_, e) => { if (_running) { e.Cancel = true; RequestCancel(); } };
        Closed += (_, _) => _stop.Dispose();
    }

    private void RequestCancel()
    {
        _stop.Cancel();
        Stop.IsEnabled = false;
        Progress.Text = "正在取消，已完成项目将保留。";
    }

    private void Cancel(object sender, RoutedEventArgs e)
    {
        if (_running) RequestCancel(); else Close();
    }

    private async void Begin(object sender, RoutedEventArgs e)
    {
        if (Batch != null) { Close(); return; }
        _running = true;
        Start.IsEnabled = Directories.IsEnabled = Flatten.IsEnabled = false;
        Bar.Visibility = Visibility.Visible;
        Progress.Text = "正在查找图片…";
        try
        {
            var plan = _plan with { Flatten = Flatten.IsChecked == true,
                Folder = _plan.Project == null ? Storage : _plan.Folder,
                Storage = _plan.Project != null && Directories.SelectedIndex != 0 ? Storage : null };
            void Report(string text) => Dispatcher.InvokeAsync(() =>
            {
                if (_running && !_stop.IsCancellationRequested) Progress.Text = text;
            });
            Batch = _scan ? await ResourceManager.Shared.ScanAsync(_plan.Project, _plan.Folder, _stop.Token, Report) :
                await ResourceManager.Shared.ImportBatchAsync(plan, conflict => Dispatcher.Invoke(() =>
            {
                if (_stop.IsCancellationRequested) return new Decision(ImportChoice.Cancel);
                var dialog = new ImportConflictWindow(conflict) { Owner = this };
                dialog.ShowDialog();
                return dialog.Result;
            }), _stop.Token, Report);
            Progress.Text = Batch.Summary + "\n逐项结果见「导入 → 导入历史」。";
            Start.Content = "关闭";
            Stop.Visibility = Visibility.Collapsed;
        }
        catch (Exception ex) { Progress.Text = ex.Message; }
        finally
        {
            _running = false;
            Bar.Visibility = Visibility.Collapsed;
            Start.IsEnabled = Stop.IsEnabled = true;
        }
    }
}
