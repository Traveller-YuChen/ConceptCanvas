using System.Windows;
using static ConceptCanvas.ResourceManagement.ResourceStore;

namespace ConceptCanvas.ResourceManagement;

public partial class ImportHistoryWindow : Window
{
    private readonly ResourceStore? _store;
    private readonly ImportBatch? _scan;
    private int _request;
    internal Task Pending { get; private set; } = Task.CompletedTask;
    private record HistoryRow(string Title, string Detail, string Extra = "");

    internal ImportHistoryWindow(ResourceStore store, List<BatchHeader> history, bool duplicates)
    {
        _store = store;
        Initialize(history, duplicates);
    }

    internal ImportHistoryWindow(ImportBatch scan)
    {
        _scan = scan;
        Initialize([new(scan.Id, scan.Target, scan.Summary, true)], true);
    }

    private void Initialize(List<BatchHeader> history, bool duplicates)
    {
        InitializeComponent();
        Title = duplicates ? "重复资源" : "导入历史";
        Duplicates.IsChecked = duplicates;
        Batches.ItemsSource = history;
        int first = duplicates ? history.FindIndex(b => b.HasMatches) : 0;
        if (history.Count == 0) Destination.Text = "暂无导入记录";
        else Batches.SelectedIndex = Math.Max(first, 0);
        Closed += (_, _) => ++_request;
    }

    private void Refresh(object sender, RoutedEventArgs e)
    {
        if (Batches.SelectedItem is BatchHeader header)
            Pending = LoadAsync(header, Duplicates.IsChecked == true, ++_request);
    }

    private async Task LoadAsync(BatchHeader header, bool duplicates, int request)
    {
        Destination.Text = header.Target + "  ·  正在读取…";
        Results.ItemsSource = null;
        try
        {
            var rows = await Task.Run(() => Rows(_scan?.Items ?? _store!.ReadItems(header.Id), duplicates));
            if (request != _request) return;
            Destination.Text = header.Target;
            Results.ItemsSource = rows;
        }
        catch (Exception ex) { if (request == _request) Destination.Text = "读取失败 · " + ex.Message; }
    }

    private static List<HistoryRow> Rows(List<ImportItem> items, bool duplicates)
    {
        static HistoryRow Row(ImportItem item) => new($"{item.Result}  ·  {System.IO.Path.GetFileName(item.Source)}",
            item.Source + (item.Detail.Length == 0 ? "" : "\n" + item.Detail),
            item.Match == "" ? "" : "匹配资源  " + (item.MatchPath == "" ? item.Match : item.MatchPath));
        if (!duplicates) return items.Select(Row).ToList();
        var rows = new List<HistoryRow>();
        foreach (var group in items.Where(i => i.Match.Length != 0).GroupBy(i => i.Hash))
        {
            rows.Add(new($"相同内容  ·  {group.Count()} 条记录", "SHA-256  " + group.Key));
            rows.AddRange(group.Select(Row));
        }
        if (rows.Count == 0) rows.Add(new("此批次没有记录重复项。", ""));
        return rows;
    }
}
