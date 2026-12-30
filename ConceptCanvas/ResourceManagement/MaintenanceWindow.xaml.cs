using System.Windows;

namespace ConceptCanvas.ResourceManagement;

public partial class MaintenanceWindow : Window
{
    private readonly ResourceManager _manager;
    private JobPlan? _saved;
    private string? _started;
    private int _request;
    internal Task Pending { get; private set; } = Task.CompletedTask;
    private Job Current => ((JobPlan)Jobs.SelectedItem).Id;

    internal MaintenanceWindow(ResourceManager manager, Job job = Job.Uncheck, string? started = null)
    {
        _manager = manager;
        InitializeComponent();
        Jobs.ItemsSource = JobPlan.Defaults;
        _started = started;
        Jobs.SelectedItem = JobPlan.Default(job);
        _manager.JobsChanged += Changed;
        Closed += (_, _) => { _manager.JobsChanged -= Changed; ++_request; };
    }

    private void Selected(object sender, System.Windows.Controls.SelectionChangedEventArgs e)
    {
        if (Jobs.SelectedItem == null) return;
        if (e.RemovedItems.Count > 0) _started = null;
        _saved = null;
        History.ItemsSource = null;
        Notice.Text = Schedule.Text = "";
        Description.Text = Current switch
        {
            Job.Uncheck => "按原始导入时间整理。停用后，数量触发也会暂停。",
            Job.Ignored => "删除过期忽略记录，不主动扫描。停用后，访问时也不会自动清理。",
            Job.Imports => "永久清理到期批次历史，保留未处理重复组、有效忽略记录、回收站与 Uncheck 依赖。不会删除图片。",
            Job.Decisions => "精简已处理组的成员明细，保留处理状态。未处理和已忽略的组保持不变。",
            Job.Logs => "仅清理任务执行历史。任务设置和最近成功时间保留。",
            Job.Recycle => "默认关闭。启用后才可清理，至少提前 24 小时预告。保留有已登记引用的已删除原图。修改设置后重新预告。",
            Job.Scan => "全局扫描重复图片，结果写入导入历史。取消后保留已检查记录。",
            _ => "核对原图和回收站备份，异常可在回收站复查。不会自动修复或删除文件。"
        };
        Pending = RefreshAsync();
    }

    private void Changed() => Dispatcher.InvokeAsync(() => { if (IsLoaded) Pending = RefreshAsync(); });

    private void Buttons()
    {
        bool active = _manager.Active(Current);
        Enabled.IsEnabled = Options.IsEnabled = Save.IsEnabled = Reset.IsEnabled = Run.IsEnabled = !active && _saved != null;
        if (Current == Job.Recycle && _saved?.Enabled != true) Run.IsEnabled = false;
        Stop.IsEnabled = active;
        Stop.Content = active ? "取消执行" : "未运行";
        Run.Content = active ? "执行中或等待中" : "立即执行";
    }

    private async Task RefreshAsync()
    {
        int request = ++_request;
        Job id = Current;
        string? stamp = _started;
        Buttons();
        try
        {
            var (state, rows) = await Task.Run(() => (_manager.Store.Schedule(id), _manager.Store.JobHistory(id, stamp)));
            if (request != _request) return;
            if (_saved == null)
            {
                _saved = state.Plan;
                Enabled.IsChecked = _saved.Enabled;
                Period.Text = _saved.Period.ToString();
                Keep.Text = _saved.Retention.ToString();
                Limit.Text = _saved.Threshold.ToString();
                Retries.Text = _saved.Retries.ToString();
                KeepPanel.Visibility = _saved.Retention > 0 ? Visibility.Visible : Visibility.Collapsed;
                LimitPanel.Visibility = _saved.Threshold > 0 ? Visibility.Visible : Visibility.Collapsed;
            }
            string next = state.Next == null ? "已停用" : state.Due(DateTime.Now) ? "下次检查时执行" : state.Next.Value.ToString("yyyy-MM-dd HH:mm");
            string last = state.Success?.ToString("yyyy-MM-dd HH:mm:ss") ?? "暂无";
            Schedule.Text = $"下次计划  {next}     最近成功  {last}\n上次结果  {(state.Summary == "" ? "暂无" : state.Summary)}";
            HistoryTitle.Text = stamp == null ? "执行历史 · 最近 100 条" : "通知对应的执行记录";
            if (stamp != null && rows.Count == 0) Notice.Text = "执行记录已失效。";
            History.ItemsSource = rows;
            Buttons();
        }
        catch (Exception ex) { if (request == _request) Notice.Text = ex.Message; }
    }

    private JobPlan ReadPlan()
    {
        int Value(string text) => int.TryParse(text, out int n) ? n : throw new ArgumentException("请输入整数。");
        return _saved! with { Enabled = Enabled.IsChecked == true, Period = Value(Period.Text),
            Retention = Value(Keep.Text), Threshold = Value(Limit.Text), Retries = Value(Retries.Text) };
    }

    private void SavePlan(object sender, RoutedEventArgs e) => Pending = SaveAsync(sender == Reset);

    private async Task SaveAsync(bool reset)
    {
        IsEnabled = false;
        try
        {
            var plan = reset ? JobPlan.Default(Current) : ReadPlan();
            if (plan.Id == Job.Recycle && plan.Enabled && plan != _saved &&
                MessageBox.Show(this, $"启用后将永久清除超过 {plan.Retention} 天的已删除原图、历史版本和合并副本。离线画布可能未登记引用。至少提前 24 小时预告，清除后无法撤销。确认保存？",
                    "回收站到期清理", MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.No) != MessageBoxResult.Yes) return;
            await Task.Run(() => _manager.Store.Configure(plan));
            _saved = null;
            Notice.Text = reset ? "已恢复默认设置。" : "设置已保存。";
            await RefreshAsync();
        }
        catch (Exception ex) { Notice.Text = ex.Message; }
        finally { IsEnabled = true; }
    }

    private void Start(object sender, RoutedEventArgs e)
    {
        try
        {
            if (ReadPlan() != _saved) { Notice.Text = "请先保存设置。"; return; }
            if (Current == Job.Recycle && MessageBox.Show(this, "现在检查回收站并永久清除已到期且已预告满 24 小时的文件？",
                "回收站到期清理", MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.No) != MessageBoxResult.Yes) return;
            if (Current is Job.Imports or Job.Ignored or Job.Logs or Job.Decisions &&
                MessageBox.Show(this, $"立即处理超过 {_saved!.Retention} 天的记录？清理后无法撤销。",
                "确认维护", MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.No) != MessageBoxResult.Yes) return;
            Pending = RunAsync(Current);
        }
        catch (Exception ex) { Notice.Text = ex.Message; }
    }

    private async Task RunAsync(Job id)
    {
        _started = null;
        Notice.Text = "正在等待或执行…";
        Run.IsEnabled = false;
        try
        {
            var result = await _manager.RunJobAsync(id);
            if (Current == id) Notice.Text = result.State + " · " + result.Detail.Split('\n')[0];
        }
        catch (Exception ex) { if (Current == id) Notice.Text = ex.Message; }
        if (Current == id) await RefreshAsync();
    }

    private void Cancel(object sender, RoutedEventArgs e)
    {
        _manager.Cancel(Current);
        Notice.Text = "正在取消…";
    }
}
