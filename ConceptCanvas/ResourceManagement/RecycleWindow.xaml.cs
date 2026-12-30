using System.Windows;
using static ConceptCanvas.ResourceManagement.ResourceStore;

namespace ConceptCanvas.ResourceManagement;

public partial class RecycleWindow : Window
{
    private readonly ResourceManager _manager;
    private bool _restoring;
    internal Task Pending { get; private set; }

    private readonly string? _warning;
    internal RecycleWindow(ResourceManager manager, string? warning = null)
    {
        _manager = manager;
        _warning = warning;
        InitializeComponent();
        if (warning != null)
        {
            Title = Heading.Text = "资源回收站 · 本次预告";
            Audit.Visibility = Visibility.Collapsed;
        }
        Closing += (_, e) => e.Cancel = _restoring;
        Pending = LoadAsync(false);
    }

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
            Entries.ItemsSource = rows;
            int problems = rows.Count(r => r.Problem != "");
            Status.Text = notice + $"可选备份 {rows.Count - problems} 项  ·  异常 {problems} 项";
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
            ? $"当前图片为 {current.Caption}。恢复版本将影响已有引用，现版会存入回收站。恢复为独立图片则使用新 ID。"
            : item?.Original != null ? "恢复到原目录，使用新 ID。同名时自动编号，原有引用保持不变。" : "";
    }

    private void FixFile(object sender, RoutedEventArgs e)
    {
        if (Entries.SelectedItem is not BinItem { Repair: { } repair } || _restoring) return;
        var dialog = new RepairWindow(_manager, repair) { Owner = this };
        if (dialog.ShowDialog() == true) Pending = LoadAsync(true, dialog.Notice + "  ·  ");
    }

    private void Restore(object sender, RoutedEventArgs e)
    {
        if (Entries.SelectedItem is not BinItem { Original: { } original } item || _restoring) return;
        bool independent = sender == Copy;
        if (!independent && !item.Deleted)
        {
            if (ResourceDrafts.HasPending(original.Id)) { Status.Text = "请先保存当前图片的属性草稿。"; return; }
            if (MessageBox.Show(this, $"将「{item.Current?.Caption}」恢复到所选版本？所有引用会显示恢复后的图片，当前版本将移入回收站。",
                "确认恢复版本", MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.No) != MessageBoxResult.Yes) return;
        }
        Pending = RestoreAsync(item, independent);
    }

    private async Task RestoreAsync(BinItem item, bool independent)
    {
        _restoring = true;
        IsEnabled = false;
        Status.Text = "正在校验并恢复…";
        try
        {
            var image = await _manager.RestoreAsync(item, independent);
            await LoadAsync(false, $"已恢复「{image.Caption}」  ·  ");
        }
        catch (Exception ex) { Status.Text = "恢复失败 · " + ex.Message; }
        finally { IsEnabled = true; _restoring = false; }
    }
}
