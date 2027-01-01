using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Threading;
using ConceptCanvas.CanvasEditor;
using ConceptCanvas.TextEditor;

namespace ConceptCanvas.Shell;

public partial class MainWindow
{
    internal record Hit(string Path, string Location, string Preview, string Query,
        Guid? Node = null, int Line = 0, EdgeSearchTarget? Relation = null);
    private record Note(Guid Id, string Name, string Body);
    private record Link(EdgeSearchTarget Target, string Caption);
    private record Source(string? Text, Note[] Nodes, Link[] Links);
    private CancellationTokenSource? _search;
    private const int ResultLimit = 200;

    private static Source Capture(IEnumerable<CanvasBlockItem> nodes, IReadOnlyList<CanvasEdge> edges, bool live)
    {
        var links = new Link[edges.Count];
        var groups = edges.Select((edge, index) => (edge, index))
            .GroupBy(item => (From: item.edge.From.Key, To: item.edge.To.Key, item.edge.Label));
        foreach (var group in groups)
        {
            int count = group.Count();
            int number = 0;
            foreach (var (edge, index) in group)
            {
                var target = new EdgeSearchTarget(group.Key.From, group.Key.To, group.Key.Label,
                    ++number, count, live ? new(edge) : null, live ? null : edge.Origin);
                links[index] = new(target, $"{edge.From.Caption} → {edge.To.Caption}");
            }
        }
        return new(null, nodes.Select(n => new Note(n.Id, n.Name, n.Body)).ToArray(), links);
    }

    // 仅在界面线程读取正在编辑的内容。后台检索不访问控件，也不写入草稿。
    private Dictionary<string, Source> OpenSources(string root)
    {
        var sources = new Dictionary<string, Source>(StringComparer.OrdinalIgnoreCase);
        foreach (var tab in _viewModel.Navigation.OpenPages)
        {
            var pages = _viewModel.PageManager;
            if (!pages.TryGetState(tab.PageId, out var state) || string.IsNullOrEmpty(state?.Path) ||
                !pages.TryGetController(tab.PageId, out var page)) continue;
            string relative = Path.GetRelativePath(root, state.Path);
            if (Path.IsPathRooted(relative) || relative.StartsWith(@"..\", StringComparison.Ordinal)) continue;
            if (page is TextPageController text) sources[state.Path] = new Source(text.Content, [], []);
            if (page is CanvasPageController canvas) sources[state.Path] = Capture(canvas.Nodes, canvas.Edges, live: true);
        }
        return sources;
    }

    private static string Snippet(string value, int match)
    {
        int start = Math.Max(0, match - 14);
        int length = Math.Min(value.Length - start, 54);
        return (start > 0 ? "…" : "") + value.Substring(start, length).Replace('\r', ' ').Replace('\n', ' ')
            + (start + length < value.Length ? "…" : "");
    }

    private static (List<Hit> Hits, int Skipped) Scan(string root, string query,
        Dictionary<string, Source> opened, CancellationToken token)
    {
        var hits = new List<Hit>();
        int skipped = 0;
        var folders = new Queue<string>();
        folders.Enqueue(root);
        while (folders.TryDequeue(out var folder))
        {
            token.ThrowIfCancellationRequested();
            Entry[] entries;
            try { entries = ListEntries(folder, token); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                skipped++;
                continue;
            }
            foreach (var entry in entries)
            {
                token.ThrowIfCancellationRequested();
                if (entry.IsFolder && folder == root && Path.GetFileName(entry.Path).Equals(BinName, StringComparison.OrdinalIgnoreCase)) continue;
                if (entry.IsFolder) { folders.Enqueue(entry.Path); continue; }
                string path = entry.Path;
                string relative = Path.GetRelativePath(root, path);
                try
                {
                    opened.TryGetValue(path, out var source);
                    if (Path.GetFileName(path).Contains(query, StringComparison.OrdinalIgnoreCase))
                        hits.Add(new(path, "文件 · " + relative, Path.GetFileName(path), query));
                    if (path.EndsWith(CanvasFile.Extension, StringComparison.OrdinalIgnoreCase))
                    {
                        if (source == null)
                        {
                            var saved = CanvasFile.ReadVersioned(path).Data;
                            source = Capture(saved.Nodes, saved.Edges, live: false);
                        }
                        foreach (var node in source.Nodes)
                        {
                            token.ThrowIfCancellationRequested();
                            int at = node.Body.IndexOf(query, StringComparison.OrdinalIgnoreCase);
                            bool title = node.Name.Contains(query, StringComparison.OrdinalIgnoreCase);
                            if (title || at >= 0)
                                hits.Add(new(path, (title ? "节点" : "正文") + " · " + relative,
                                    node.Name + (at >= 0 ? "  " + Snippet(node.Body, at) : ""), query, node.Id));
                            if (hits.Count >= ResultLimit) return (hits, skipped);
                        }
                        foreach (var link in source.Links)
                        {
                            token.ThrowIfCancellationRequested();
                            var target = link.Target;
                            if (target.Label.Contains(query, StringComparison.OrdinalIgnoreCase))
                            {
                                string kind = target.Count > 1 ? $"关系 {target.Number}/{target.Count}" : "关系";
                                hits.Add(new(path, kind + " · " + relative, target.Label + "  " + link.Caption,
                                    query, target.From.Id, Relation: target));
                            }
                            if (hits.Count >= ResultLimit) return (hits, skipped);
                        }
                    }
                    else
                    {
                        using TextReader reader = source?.Text is string text ?
                            new StringReader(text) : new StreamReader(path);
                        int number = 0;
                        while (reader.ReadLine() is string line)
                        {
                            token.ThrowIfCancellationRequested();
                            number++;
                            int at = line.IndexOf(query, StringComparison.OrdinalIgnoreCase);
                            if (at >= 0) hits.Add(new(path, $"第 {number} 行 · {relative}",
                                Snippet(line, at), query, Line: number));
                            if (hits.Count >= ResultLimit) return (hits, skipped);
                        }
                    }
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException)
                {
                    skipped++;
                }
                if (hits.Count >= ResultLimit) return (hits, skipped);
            }
        }
        return (hits, skipped);
    }

    private void ResetResults()
    {
        _search?.Cancel();
        _search = null;
        Matches.ItemsSource = null;
        ResultsPanel.Visibility = Visibility.Collapsed;
        FolderTree.Visibility = Visibility.Visible;
    }

    private void QueryChanged(object sender, TextChangedEventArgs e)
    {
        CancelCreation();
        ResetResults();
        ClearQuery.Visibility = Query.Text.Length == 0 ? Visibility.Collapsed : Visibility.Visible;
        SearchHint.Visibility = Query.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    private void ClearSearch(object sender, RoutedEventArgs e)
    {
        Query.Clear();
        Query.Focus();
    }

    internal async Task SearchAsync()
    {
        if (_folderReads == null) return;
        ResetResults();
        string term = Query.Text.Trim();
        if (_folder == null || term.Length == 0) return;
        using var request = new CancellationTokenSource();
        _search = request;
        FolderTree.Visibility = Visibility.Collapsed;
        ResultsPanel.Visibility = Visibility.Visible;
        SearchStatus.Text = "正在搜索…";
        try
        {
            string root = _folder;
            var sources = OpenSources(root);
            var (hits, skipped) = await Task.Run(() => Scan(root, term, sources, request.Token), request.Token);
            if (request.IsCancellationRequested) return;
            Matches.ItemsSource = hits.Take(ResultLimit).ToArray();
            SearchStatus.Text = (hits.Count >= ResultLimit ? $"仅显示前 {ResultLimit} 条" :
                hits.Count == 0 ? "未找到匹配内容" : $"找到 {hits.Count} 条结果")
                + (skipped > 0 ? $" · 跳过 {skipped} 项" : "");
        }
        catch (OperationCanceledException) when (request.IsCancellationRequested) { }
        catch (Exception ex)
        {
            if (!request.IsCancellationRequested) SearchStatus.Text = "搜索失败，" + ex.Message;
        }
        finally { if (_search == request) _search = null; }
    }

    private async void SearchKeys(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Escape)
        {
            ClearSearch(sender, e);
            e.Handled = true;
        }
        else if (e.Key == Key.Enter)
        {
            e.Handled = true;
            if (e.IsRepeat) return;
            if (sender == Query) await SearchAsync();
            else if (Matches.SelectedItem is Hit hit) await JumpAsync(hit);
        }
        else if (sender == Query && e.Key == Key.Down && Matches.Items.Count > 0)
        {
            Matches.SelectedIndex = 0;
            Matches.ScrollIntoView(Matches.SelectedItem);
            Matches.UpdateLayout();
            (Matches.ItemContainerGenerator.ContainerFromIndex(0) as ListBoxItem)?.Focus();
            e.Handled = true;
        }
    }

    private async void OpenMatch(object sender, MouseButtonEventArgs e)
    {
        if (e.OriginalSource is DependencyObject origin &&
            ItemsControl.ContainerFromElement(Matches, origin) is ListBoxItem { Content: Hit hit })
            await JumpAsync(hit);
    }

    internal async Task JumpAsync(Hit hit)
    {
        if (_folderReads == null) return;
        var tree = _folderReads;
        try
        {
            if (CurrentPageHost.Content is CanvasPageView active && active.RelationPanel.IsVisible)
            {
                SearchStatus.Text = "请先确认或取消关系编辑";
                return;
            }
            await _viewModel.OpenLocalFileAsync(hit.Path);
            await Dispatcher.InvokeAsync(() => {}, DispatcherPriority.Loaded);
            if (_folderReads != tree || !Matches.Items.Contains(hit)) return;
            Matches.SelectedItem = hit;
            var detached = _textWindows.Values.FirstOrDefault(window =>
                string.Equals(window.Controller.FilePath, hit.Path, StringComparison.OrdinalIgnoreCase));
            var tab = detached?.Tab ?? _viewModel.TabManager.SelectedItem;
            if (tab == null || !_viewModel.PageManager.TryGetState(tab.PageId, out var state) ||
                !string.Equals(state?.Path, hit.Path, StringComparison.OrdinalIgnoreCase)) return;
            object? target = detached?.Page ?? CurrentPageHost.Content;
            if (target is FrameworkElement element) element.UpdateLayout();
            if (hit.Node is Guid id && target is CanvasPageView canvas)
            {
                if (canvas.Locate(id, hit.Query, hit.Relation)) return;
            }
            else if (hit.Line > 0 && target is TextPageView view)
            {
                view.ShowSource();
                var editor = view.Editor;
                string content = editor.Text;
                int start = 0;
                for (int i = 1; i < hit.Line; i++)
                {
                    int end = content.IndexOfAny(['\r', '\n'], start);
                    if (end < 0) { start = content.Length; break; }
                    start = end + 1;
                    if (content[end] == '\r' && start < content.Length && content[start] == '\n') start++;
                }
                int limit = content.IndexOfAny(['\r', '\n'], start);
                int match = content.IndexOf(hit.Query, start, (limit < 0 ? content.Length : limit) - start,
                    StringComparison.OrdinalIgnoreCase);
                if (match >= 0)
                {
                    editor.Focus();
                    editor.Select(match, hit.Query.Length);
                    int line = editor.GetLineIndexFromCharacterIndex(match);
                    if (line >= 0) editor.ScrollToLine(line);
                    return;
                }
            }
            else return;
            SearchStatus.Text = "内容已变化，请重新搜索";
        }
        catch (Exception ex) { if (_folderReads == tree) SearchStatus.Text = "打开失败，" + ex.Message; }
    }
}
