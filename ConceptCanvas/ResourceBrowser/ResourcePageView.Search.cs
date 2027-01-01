using ConceptCanvas.Dialogs;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;

namespace ConceptCanvas.ResourceManagement;

public partial class ResourcePageView
{
    internal record SearchOrigin(string[] Keys,double Offset,int Order,double Size,string[] Filters,string? Type,string Pane);
    private SearchOrigin? _returnView;
    private bool Searching => _returnView != null;
    private bool _resultList = true;
    private bool _recursive = true;

    private void SearchChanged()
    {
        if (InArchive) { ShowArchive(); return; }
        if (Search.Text.Trim().Length == 0)
        {
            var original = _returnView;
            RestoreSearchState();
            Display(original?.Offset ?? 0,original != null);
        }
        else
        {
            if (!Searching)
            {
                _returnView = new(_selected.ToArray(),Scroll.VerticalOffset,_order,_size,_filters.ToArray(),_type,_pane);
                _resultList = _recursive = true;
                _order = 0;
                Status.Text = "";
            }
            Display();
        }
        FitBrowser();
    }

    private void RestoreSearchState()
    {
        if (_returnView is not {} state) return;
        _returnView = null;
        _order = state.Order;
        _size = state.Size;
        _type = state.Type;
        _pane = state.Pane;
        _filters.Clear();
        _filters.UnionWith(state.Filters);
        _selected.Clear();
        _selected.UnionWith(state.Keys);
    }

    private void EndSearch(object? sender = null, RoutedEventArgs? e = null)
    {
        Search.Clear();
        Cards.Focus();
    }

    internal void SetRecursive(bool value)
    {
        _recursive = value;
        Display();
    }

    private void ChooseScope(object sender, RoutedEventArgs e)
    {
        var menu = PanelMenu.Create((Button)sender);
        bool canLimit = Location == Global || Location.StartsWith(Global+"/") || InProject;
        foreach (bool deep in new[] { true,false })
        {
            var option = PanelMenu.Item(deep ? "包含子目录" : "仅当前目录",deep || canLimit,check: _recursive == deep);
            option.Click += (_,_) => SetRecursive(deep);
            menu.Items.Add(option);
        }
        menu.IsOpen = true;
    }

    internal void RevealResult(Entry entry)
    {
        var parent = entry.Folder ? ParentPath(entry.Path) : IsPending(entry.Path) ? Pending : entry.Path;
        if (!_nodes.ContainsKey(parent)) return;
        RestoreSearchState();
        _filters.Clear();
        _type = null;
        Navigate(parent);
        int index = Entries.FindIndex(i => i.Key == entry.Key);
        if (index < 0) return;
        SelectEntry(index,System.Windows.Input.ModifierKeys.None);
        Scroll.ScrollToVerticalOffset(Bounds(index).Top);
        Cards.Focus();
    }

    private FrameworkElement ResultInfo(Entry entry,double width)
    {
        var grid = new Grid { Width=width, Margin=new Thickness(10,0,0,0), VerticalAlignment=VerticalAlignment.Center };
        grid.ColumnDefinitions.Add(new ColumnDefinition());
        bool wide = width >= 440;
        if (wide) grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(194) });
        var lines = new StackPanel();
        string location = entry.Folder ? ParentPath(entry.Path) : entry.Path;
        var name = new TextBlock { TextTrimming = TextTrimming.CharacterEllipsis, FontWeight=FontWeights.SemiBold };
        string query = Search.Text.Trim();
        string title = entry.DisplayName;
        if (!ResourceQuery.Matches(title,query))
        {
            var alias = entry.Image is { } pic && Location == Home
                ? _files.FirstOrDefault(i => Virtual(i.Path) && i.Image?.Id == pic.Id && ResourceQuery.Matches(i.Label,query))?.Label : null;
            string? original = alias ?? entry.Image?.Name ?? Path.GetFileName(entry.Text?.Relative);
            if (original != null) title += "  ·  " + original;
        }
        int start = 0;
        int at;
        while (query.Length > 0 && (at = title.IndexOf(query,start,StringComparison.OrdinalIgnoreCase)) >= 0)
        {
            name.Inlines.Add(new Run(title[start..at]));
            var run = new Run(title.Substring(at,query.Length));
            run.SetResourceReference(TextElement.BackgroundProperty,"Brush.ButtonPressedBackground");
            run.SetResourceReference(TextElement.ForegroundProperty,"Brush.TabHighlight");
            name.Inlines.Add(run);
            start = at + query.Length;
        }
        name.Inlines.Add(new Run(title[start..]));
        name.ToolTip = title;
        lines.Children.Add(name);
        var path = new TextBlock { Text=location, ToolTip=location, FontSize=12, TextTrimming=TextTrimming.CharacterEllipsis };
        path.SetResourceReference(ForegroundProperty,"Brush.TextSecondary");
        lines.Children.Add(path);
        grid.Children.Add(lines);
        string kind = entry.Folder ? "文件夹" : entry.Extension.TrimStart('.').ToUpperInvariant();
        var meta = new TextBlock { Text = kind, FontSize=12, VerticalAlignment=VerticalAlignment.Center,
            TextTrimming=TextTrimming.CharacterEllipsis };
        meta.SetResourceReference(ForegroundProperty,"Brush.TextSecondary");
        if (wide) { Grid.SetColumn(meta,1); grid.Children.Add(meta); }
        else lines.Children.Add(meta);
        if (!entry.Folder) _ = ReadFileInfo(entry,meta,kind,wide);
        return grid;
    }

    private static async Task ReadFileInfo(Entry entry,TextBlock label,string kind,bool wide)
    {
        try
        {
            string root = ResourceManager.Shared.Root;
            label.Text = await Task.Run(() =>
            {
                string file = entry.Text is {} doc ? LibraryRoot.Managed(root,doc.Relative)
                    : LibraryRoot.ImageFile(root,entry.Image!.RelativePath);
                var info = new FileInfo(file);
                string size = info.Length < 1024 ? $"{info.Length} B" : info.Length < 1048576 ?
                    $"{info.Length / 1024d:0.#} KB" : $"{info.Length / 1048576d:0.#} MB";
                return $"{kind}   ·   {size}" + (wide ? "\n修改于 " : "   ") + $"{info.LastWriteTime:yyyy-MM-dd HH:mm}";
            });
        }
        catch (Exception) { label.Text = kind + "   ·   文件信息不可用"; }
    }
}
