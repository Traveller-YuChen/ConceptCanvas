using System.Windows;
using static ConceptCanvas.ResourceManagement.ResourceStore;

namespace ConceptCanvas.ResourceManagement;

public partial class ImportHistoryWindow : Window
{
    private readonly ResourceStore _store;
    private int _request;
    internal Task Pending { get; private set; } = Task.CompletedTask;
    private record HistoryRow(string Title, string Detail, string Extra = "", string? Group = null,
        IgnoredEntry? Entry = null);

    internal ImportHistoryWindow(ResourceStore store)
    {
        _store = store;
        InitializeComponent();
        Title = Heading.Text = "已忽略记录";
        Batches.Visibility = Duplicates.Visibility = Visibility.Collapsed;
        IgnoredActions.Visibility = Visibility.Visible;
        Closed += (_, _) => ++_request;
        Pending = LoadIgnoredAsync([]);
    }

    private void RefreshIgnored(object sender, RoutedEventArgs e) => Pending = LoadIgnoredAsync([]);

    private void Restore(object sender, RoutedEventArgs e)
    {
        var selected = Results.SelectedItems.Cast<HistoryRow>().Select(r => r.Entry!).ToArray();
        if (selected.Length == 0) { Destination.Text = "请选择要恢复的记录。"; return; }
        Pending = LoadIgnoredAsync(selected);
    }

    private void ShowSource(object sender, RoutedEventArgs e)
    {
        if (Results.SelectedItems.Count != 1 || Results.SelectedItem is not HistoryRow { Entry: { } entry })
        {
            Destination.Text = "请选择一条记录查看来源批次。";
            return;
        }
        new ImportHistoryWindow(_store, [new(entry.Batch, entry.Source, entry.Batch, true)], true)
            { Owner = this }.ShowDialog();
        Pending = LoadIgnoredAsync([]);
    }

    private async Task LoadIgnoredAsync(IgnoredEntry[] restore)
    {
        int request = ++_request;
        IgnoredActions.IsEnabled = Results.IsEnabled = false;
        Destination.Text = "正在更新忽略记录…";
        try
        {
            var policy = await Task.Run(() => _store.Schedule(Job.Ignored).Plan);
            var rows = await Task.Run(() =>
            {
                if (restore.Length > 0) _store.RestoreIgnored(restore);
                return _store.IgnoredEntries().Select(entry => new HistoryRow(
                    $"{entry.Start.ToLocalTime():yyyy-MM-dd HH:mm:ss} 忽略  ·  {entry.Members.Length} 个资源  ·  " +
                    (policy.Enabled ? $"{entry.Start.AddDays(policy.Retention).ToLocalTime():yyyy-MM-dd HH:mm:ss} 到期" : "自动清理已停用"),
                    $"{entry.Source}  ·  批次 {entry.Batch}\n" + string.Join("\n", entry.Members),
                    "SHA-256  " + entry.Hash, Entry: entry)).ToList();
            });
            if (request != _request) return;
            Results.ItemsSource = rows;
            Destination.Text = $"共 {rows.Count} 组  ·  {(policy.Enabled ? $"保留 {policy.Retention} 天" : "自动清理已停用")}。恢复仅撤销所选记录，不会自动扫描。";
        }
        catch (Exception ex) { if (request == _request) Destination.Text = "更新失败 · " + ex.Message; }
        finally { IgnoredActions.IsEnabled = Results.IsEnabled = true; }
    }

    internal ImportHistoryWindow(ResourceStore store, List<BatchHeader> history, bool duplicates, bool failures = false)
    {
        _store = store;
        Initialize(history, duplicates, failures);
    }

    private void Initialize(List<BatchHeader> history, bool duplicates, bool failures)
    {
        InitializeComponent();
        Title = duplicates ? "重复资源" : "导入历史";
        Duplicates.IsChecked = duplicates;
        if (failures)
        {
            FailedOnly.Visibility = Visibility.Visible;
            FailedOnly.IsChecked = true;
        }
        Batches.ItemsSource = history;
        int first = duplicates ? history.FindIndex(b => b.HasMatches) : 0;
        if (history.Count == 0) Destination.Text = "暂无导入记录";
        else Batches.SelectedIndex = Math.Max(first, 0);
        Closed += (_, _) => ++_request;
    }

    private void FilterFailures(object sender, RoutedEventArgs e)
    {
        if (FailedOnly.IsChecked == true) Duplicates.IsChecked = false;
        Refresh(sender, e);
    }

    private void Refresh(object sender, RoutedEventArgs e)
    {
        if (sender == Duplicates && Duplicates.IsChecked == true) FailedOnly.IsChecked = false;
        if (Batches.SelectedItem is BatchHeader header)
            Pending = LoadAsync(header, Duplicates.IsChecked == true, ++_request);
    }

    private async Task LoadAsync(BatchHeader header, bool duplicates, int request)
    {
        Destination.Text = header.Target + "  ·  正在读取…";
        Results.ItemsSource = null;
        Actions.Visibility = Visibility.Collapsed;
        try
        {
            bool failures = FailedOnly.IsChecked == true;
            var rows = await Task.Run(() =>
            {
                var items = _store.ReadItems(header.Id);
                if (failures) items.RemoveAll(i => i.Result != "失败");
                return Rows(items, duplicates ? _store.Decisions(header.Id) : null);
            });
            if (request != _request) return;
            Destination.Text = header.Target;
            Results.ItemsSource = rows;
            if (rows.Any(r => r.Group != null))
            {
                Actions.Visibility = Visibility.Visible;
                Destination.Text += "  ·  选中任一记录即可处理整组，Ctrl 可多选。操作不会删除文件。";
            }
        }
        catch (Exception ex) { if (request == _request) Destination.Text = "读取失败 · " + ex.Message; }
    }

    private async void ChooseKeeper(object sender, RoutedEventArgs e)
    {
        if (Batches.SelectedItem is not BatchHeader header) return;
        var hashes = Results.SelectedItems.Cast<HistoryRow>().Select(r => r.Group).OfType<string>().Distinct().ToArray();
        if (hashes.Length != 1) { Destination.Text = "请只选一个重复组。"; return; }
        int request = ++_request;
        Actions.IsEnabled = false;
        try
        {
            var options = await Task.Run(() => _store.MergeOptions(header.Id, hashes[0]));
            if (request != _request) return;
            var manager = ResourceManager.Shared;
            if (manager.Store != _store) throw new InvalidOperationException("资源库已切换，请重新打开。");
            var dialog = new MergeWindow(manager, header.Id, hashes[0], options) { Owner = this };
            if (dialog.ShowDialog() == true)
            {
                await LoadAsync(header, true, request);
                if (request == _request && Results.ItemsSource != null) Destination.Text = "已合并。旧画布仍可使用原 ID，副本已移入回收站。";
            }
        }
        catch (Exception ex) { if (request == _request) Destination.Text = "无法合并 · " + ex.Message; }
        finally { Actions.IsEnabled = true; }
    }

    private void SelectBatch(object sender, RoutedEventArgs e) => Results.SelectAll();

    private void Decide(object sender, RoutedEventArgs e)
    {
        if (Batches.SelectedItem is not BatchHeader header || !Actions.IsEnabled) return;
        var hashes = Results.SelectedItems.Cast<HistoryRow>().Select(row => row.Group).OfType<string>().Distinct().ToArray();
        if (hashes.Length == 0) { Destination.Text = "请先选中要处理的重复组。"; return; }
        Pending = ApplyAsync(header, hashes, (string)((FrameworkElement)sender).Tag);
    }

    private async Task ApplyAsync(BatchHeader header, string[] hashes, string state)
    {
        int request = ++_request;
        Actions.IsEnabled = Batches.IsEnabled = Duplicates.IsEnabled = Results.IsEnabled = false;
        Destination.Text = "正在更新 " + hashes.Length + " 组…";
        try
        {
            await Task.Run(() => _store.DecideGroups(header.Id, hashes, state));
            if (request == _request) await LoadAsync(header, true, request);
        }
        catch (Exception ex) { if (request == _request) Destination.Text = "未更新 · " + ex.Message; }
        finally { Actions.IsEnabled = Batches.IsEnabled = Duplicates.IsEnabled = Results.IsEnabled = true; }
    }

    private static List<HistoryRow> Rows(List<ImportItem> items, Dictionary<string,string>? decisions)
    {
        static HistoryRow Row(ImportItem item) => new($"{item.Result}  ·  {System.IO.Path.GetFileName(item.Source)}",
            item.Source + (item.Detail.Length == 0 ? "" : "\n" + item.Detail),
            item.Match == "" ? "" : "匹配资源  " + (item.MatchPath == "" ? item.Match : item.MatchPath));
        if (decisions == null) return items.Select(Row).ToList();
        var rows = new List<HistoryRow>();
        foreach (var group in items.Where(i => i.Match.Length != 0).GroupBy(i => i.Hash))
        {
            string state = decisions.GetValueOrDefault(group.Key, "待处理");
            rows.Add(new($"{state}  ·  相同内容  ·  {group.Count()} 条记录", "SHA-256  " + group.Key, Group: group.Key));
            rows.AddRange(group.Select(item => Row(item) with { Group = group.Key }));
        }
        if (rows.Count == 0) rows.Add(new("此批次没有记录重复项。", ""));
        return rows;
    }
}
