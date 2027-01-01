using System.Windows;
using static ConceptCanvas.ResourceManagement.ResourceStore;

namespace ConceptCanvas.ResourceManagement;

public partial class ArchivePane : System.Windows.Controls.UserControl
{
    private readonly ResourceManager _manager;
    internal bool Restoring { get; private set; }
    private string _query = "";
    internal Task Pending { get; private set; }

    private bool _versions;
    private readonly string? _warning;
    internal ArchivePane(ResourceManager manager, string? warning = null, bool versions = false)
    {
        _manager = manager;
        _warning = warning;
        InitializeComponent();
        _versions = versions;
        if (versions) Heading.Text = "历史版本";
        if (warning != null)
        {
            Heading.Text = "资源回收站 · 本次预告";
            Audit.Visibility = Visibility.Collapsed;
        }
        Pending = LoadAsync(false);
    }

    internal void Filter(string text)
    {
        _query = text.Trim();
        if (Entries.ItemsSource == null) return;
        Entries.Items.Filter = value => value is BinItem row &&
            (ResourceQuery.Matches(row.Title, _query) || ResourceQuery.Matches(row.Detail, _query));
        int problems = Entries.Items.Cast<BinItem>().Count(r => r.Problem.Length != 0);
        Status.Text = _notice + $"共 {Entries.Items.Count} 项  ·  异常 {problems} 项";
    }

    private string _notice = "";
    internal void Reload() => Pending = LoadAsync(false);

    private void Refresh(object sender, RoutedEventArgs e) => Pending = LoadAsync(false);
    private void CheckFiles(object sender, RoutedEventArgs e) => Pending = LoadAsync(true);

    private async Task LoadAsync(bool audit, string notice = "")
    {
        IsEnabled = false;
        Entries.ItemsSource = null;
        Status.Text = audit ? "正在核对在用图片和回收站备份…" : "正在读取…";
        try
        {
            List<BinItem> rows;
            if (audit)
            {
                var result = await _manager.RunJobAsync(Job.Audit);
                rows = result.Rows ?? throw new InvalidOperationException(result.Detail);
            }
            else rows = await Task.Run(() => _manager.Store.BinItems());
            if (_warning != null)
            {
                var leaves = await Task.Run(() => _manager.Store.WarnedLeaves(_warning));
                rows.RemoveAll(row => !leaves.Contains(row.Leaf));
                if (rows.Count == 0) notice += "本次预告已失效或全部处理。";
            }
            if (!audit && _warning == null)
                rows.RemoveAll(row => row.Problem.Length == 0 && row.Deleted == _versions);
            Entries.ItemsSource = rows;
            _notice = notice;
            Filter(_query);
            Hint.Text = audit ? "检查完成。异常项已排在前面，未自动修改任何文件。" : "选择一项查看恢复方式。";
        }
        catch (Exception ex) { Status.Text = notice + "读取失败 · " + ex.Message; }
        finally { IsEnabled = true; }
    }

    private void Selected(object sender, RoutedEventArgs e)
    {
        var item = Entries.SelectedItem as BinItem;
        Fix.Visibility = item?.Repair != null ? Visibility.Visible : Visibility.Collapsed;
        Copy.Visibility = Swap.Visibility = item?.Problem.Length > 0 ? Visibility.Collapsed : Visibility.Visible;
        if (item?.Repair is { } repair)
        {
            Copy.IsEnabled = Swap.IsEnabled = false;
            Hint.Text = repair.Sources.Count == 0 ? "可从磁盘选择原图，提交时会核验内容。" : "点「修复文件」查看匹配的来源。";
            return;
        }
        if (item?.Text != null)
        {
            Copy.IsEnabled = false;
            Swap.IsEnabled = item.Problem.Length == 0;
            Swap.Content = "还原文档";
            Hint.Text = "还原到原目录并保留项目引用，不覆盖同名文件。";
            return;
        }
        Swap.Content = item?.Deleted == true ? "恢复原图并重连" : "恢复此版本…";
        if (item?.Deleted == true)
        {
            Copy.IsEnabled = false;
            Swap.IsEnabled = true;
            Hint.Text = "恢复原 ID 和项目、画布引用。同名时自动编号，不覆盖其他文件。";
            return;
        }
        Copy.IsEnabled = item?.Original != null;
        Swap.IsEnabled = item?.Current != null;
        if (item?.ArchivedVersion == true)
        {
            Hint.Text = "原图尚在回收站。可先恢复原图，再切换版本，或将此版本恢复为独立图片。";
            return;
        }
        Hint.Text = item?.Current is { } current
            ? $"当前图片为 {current.Caption}。恢复版本将影响已有引用，现版会保留在历史版本中。恢复为独立图片则使用新 ID。"
            : item?.Original != null ? "恢复到原目录，使用新 ID。同名时自动编号，原有引用保持不变。" : "";
    }

    private void FixFile(object sender, RoutedEventArgs e)
    {
        if (Entries.SelectedItem is not BinItem { Repair: { } repair } || Restoring) return;
        var dialog = new RepairWindow(_manager, repair) { Owner = Window.GetWindow(this) };
        if (dialog.ShowDialog() == true) Pending = LoadAsync(true, dialog.Notice + "  ·  ");
    }

    private void Restore(object sender, RoutedEventArgs e)
    {
        if (Entries.SelectedItem is BinItem { Text: { } doc } && !Restoring)
        {
            Pending = RestoreText(doc);
            return;
        }
        if (Entries.SelectedItem is not BinItem { Original: { } original } item || Restoring) return;
        bool independent = sender == Copy;
        if (!independent && !item.Deleted)
        {
            if (ResourceDrafts.HasPending(original.Id)) { Status.Text = "请先保存当前图片的属性草稿。"; return; }
            if (MessageBox.Show(Window.GetWindow(this), $"将「{item.Current?.Caption}」恢复到所选版本？所有引用会显示恢复后的图片，当前版本将保存到历史版本。",
                "确认恢复版本", MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.No) != MessageBoxResult.Yes) return;
        }
        Pending = RestoreAsync(item, independent);
    }

    private async Task RestoreText(Document doc)
    {
        Restoring = true;
        IsEnabled = false;
        try
        {
            await _manager.RestoreDocumentAsync(doc);
            await LoadAsync(false,"已还原文档  ·  ");
        }
        catch (Exception ex) { Status.Text = ex.Message; }
        finally { Restoring = false; IsEnabled = true; }
    }

    private async Task RestoreAsync(BinItem item, bool independent)
    {
        Restoring = true;
        IsEnabled = false;
        Status.Text = "正在校验并恢复…";
        try
        {
            var image = await _manager.RestoreAsync(item, independent);
            await LoadAsync(false, $"已恢复「{image.Caption}」  ·  ");
        }
        catch (Exception ex) { Status.Text = "恢复失败 · " + ex.Message; }
        finally { IsEnabled = true; Restoring = false; }
    }
}
