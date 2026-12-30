using System.Windows;
using Microsoft.Win32;
using static ConceptCanvas.ResourceManagement.ResourceStore;

namespace ConceptCanvas.ResourceManagement;

public partial class RepairWindow : Window
{
    private readonly ResourceManager _manager;
    private readonly RepairTarget _repair;
    internal string Notice { get; private set; } = "";

    internal RepairWindow(ResourceManager manager, RepairTarget repair)
    {
        _manager = manager;
        _repair = repair;
        InitializeComponent();
        Heading.Text = repair.Backup == null ? "修复在用图片" : "修复回收站备份";
        Target.Text = (repair.Backup == null ? repair.Image.RelativePath : "RecycleBin/" + repair.Backup)
            + "\nSHA-256  " + repair.Image.Checksum;
        Impact.Text = (repair.Backup == null ? "沿用原 ID，画布和项目引用保持不变。移位的库内原图可直接重新关联。"
            : "只修复该备份，不改变当前使用的图片。") +
            (repair.ObservedHash == null ? "缺失文件将从来源补回。" : "异常文件将保存在资源库的 RepairBackups 目录。");
        foreach (string path in repair.Sources) Sources.Items.Add(path);
        Status.Text = repair.Sources.Count == 0 ? "没有找到相同内容，请从磁盘选择原图。" : "已按完整校验值匹配，确认时将再次核验。";
        Closing += (_, e) => e.Cancel = !IsEnabled;
    }

    private void Browse(object sender, RoutedEventArgs e)
    {
        var picker = new OpenFileDialog { Filter = "图片|*.png;*.jpg;*.jpeg;*.bmp|所有文件|*.*" };
        if (picker.ShowDialog(this) != true) return;
        if (!Sources.Items.Contains(picker.FileName)) Sources.Items.Add(picker.FileName);
        Sources.SelectedItem = picker.FileName;
        Sources.ScrollIntoView(picker.FileName);
    }

    private void Choose(object sender, RoutedEventArgs e)
    {
        Confirm.IsEnabled = Sources.SelectedItem is string;
        Status.Text = "仅接受内容与原始记录一致的图片。来源文件不会被删除。";
    }

    private async void Apply(object sender, RoutedEventArgs e)
    {
        if (!IsEnabled || Sources.SelectedItem is not string path) return;
        IsEnabled = false;
        Status.Text = "正在重新核验文件与索引…";
        try
        {
            Notice = await _manager.RepairAsync(_repair, path);
            IsEnabled = true;
            DialogResult = true;
        }
        catch (Exception ex) { IsEnabled = true; Status.Text = "修复失败 · " + ex.Message; }
    }
}
