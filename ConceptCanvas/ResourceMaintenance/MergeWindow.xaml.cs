using System.Windows;
using static ConceptCanvas.ResourceManagement.ResourceStore;

namespace ConceptCanvas.ResourceManagement;

public partial class MergeWindow : Window
{
    private readonly ResourceManager _manager;
    private readonly string _batch, _hash;
    private readonly MergeOption[] _options;
    private bool _busy;

    internal MergeWindow(ResourceManager manager, string batch, string hash, MergeOption[] options)
    {
        _manager = manager;
        _batch = batch;
        _hash = hash;
        _options = options;
        InitializeComponent();
        Choices.ItemsSource = options;
        Closing += (_, e) => e.Cancel = _busy;
    }

    private void SelectionChanged(object sender, RoutedEventArgs e)
    {
        if (Choices.SelectedItem is not MergeOption choice) return;
        var copies = _options.Where(o => o != choice).ToArray();
        Confirm.IsEnabled = false;
        if (copies.Any(o => o.HasNotes)) Status.Text = "副本含全局标签或备注，请先整理或改选保留项。";
        else if (_options.Any(o => ResourceDrafts.HasPending(o.Image.Id))) Status.Text = "请先保存组内未提交的属性。";
        else
        {
            Status.Text = $"保留 {choice.Image.Caption}，移入回收站 {copies.Length} 个副本。";
            Confirm.IsEnabled = true;
        }
    }

    private async void MergeSelected(object sender, RoutedEventArgs e)
    {
        if (_busy || Choices.SelectedItem is not MergeOption choice || !Confirm.IsEnabled) return;
        _busy = true;
        Confirm.IsEnabled = Cancel.IsEnabled = Choices.IsEnabled = false;
        Status.Text = "正在核对文件与引用…";
        try
        {
            await _manager.MergeAsync(_batch, _hash, _options, choice.Image.Id);
            _busy = false;
            DialogResult = true;
        }
        catch (Exception ex)
        {
            _busy = false;
            Cancel.IsEnabled = Choices.IsEnabled = true;
            Status.Text = ex.Message;
        }
    }
}
