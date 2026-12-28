using System.Windows;
using System.Windows.Controls;

namespace ConceptCanvas.ResourceManagement;

public partial class ResourcePageView
{
    private ResourceCatalog _catalog = new();
    private readonly HashSet<string> _filters = new(StringComparer.OrdinalIgnoreCase);
    private string _pane = "";
    private Entry? _detail;
    private int _detailRequest;
    private readonly ResourceDrafts _drafts = new();
    private ResourceDrafts.Key? _editing;
    private bool _loadingFields;

    private void EditFields(object sender, TextChangedEventArgs e)
    {
        if (_loadingFields || _editing is not { } key) return;
        _drafts.Edit(key, TagsInput.Text, NotesInput.Text);
        SaveDetails.Content = _drafts.Has(key) ? "保存属性 *" : "保存属性";
    }
    private double _paneWidth = 255;

    private void OnUsed(Guid id) => Dispatcher.InvokeAsync(() =>
    {
        if (_shell == null) return;
        _catalog.Recent.Remove(id);
        _catalog.Recent.Insert(0, id);
        if (_catalog.Recent.Count > 24) _catalog.Recent.RemoveAt(24);
        if (Location is Home or Recent) Display(Scroll.VerticalOffset, keep: true);
    });

    private bool IsPinned(string path) => _catalog.Pins.Contains((Virtual(path), path == Global ? "" : Relative(path)));

    private async void PinFolder(string path, bool pinned)
    {
        var project = Virtual(path) ? _project : null;
        if (Virtual(path) && project == null) return;
        string relative = path == Global ? "" : Relative(path);
        try
        {
            await Task.Run(() => ResourceManager.Shared.Store.Pin(project, relative, pinned));
            await ReloadAsync(pinned ? "已固定到快捷访问" : "已取消固定");
        }
        catch (Exception ex) { Status.Text = ex.Message; }
    }

    private List<Entry> Results() => ResourceQuery.Results(Location, Search.Text.Trim(), _filters, _order,
        _nodes.Keys, _files, _catalog);

    private void ToggleDetails(object sender, RoutedEventArgs e) => ShowPane(_pane == "详情" ? "" : "详情");
    private void ToggleTags(object sender, RoutedEventArgs e) => ShowPane(_pane == "标签" ? "" : "标签");
    private void CloseInspector(object sender, RoutedEventArgs e) => ShowPane("");

    internal void ShowPane(string pane)
    {
        _pane = pane;
        FitBrowser();
        UpdateDetails();
        BuildTags();
    }

    private void FitInspector()
    {
        bool show = _pane.Length != 0, narrow = ActualWidth < 560;
        if (InspectorWidth.Width.Value > 0) _paneWidth = InspectorWidth.Width.Value;
        InspectorWidth.MinWidth = show && !narrow ? 200 : 0;
        InspectorWidth.MaxWidth = show && !narrow ? ActualWidth * .46 : 0;
        InspectorWidth.Width = new GridLength(show && !narrow ? Math.Min(_paneWidth, InspectorWidth.MaxWidth) : 0);
        Grid.SetColumn(Inspector, narrow ? 1 : 2);
        Inspector.Visibility = show ? Visibility.Visible : Visibility.Collapsed;
        InspectorTitle.Text = _pane == "详情" ? "资源详情" : "按标签筛选";
        TagPane.Visibility = _pane == "标签" ? Visibility.Visible : Visibility.Collapsed;
        DetailPane.Visibility = _pane == "详情" ? Visibility.Visible : Visibility.Collapsed;
        SaveDetails.Visibility = _pane == "详情" && _detail?.Image != null ? Visibility.Visible : Visibility.Collapsed;
        DetailGrip.Visibility = show && !narrow ? Visibility.Visible : Visibility.Collapsed;
    }

    private void RenderFilters()
    {
        Filters.Children.Clear();
        foreach (string tag in _filters.ToArray())
        {
            var chip = new Button { Content = tag + "  ×", Style = (Style)FindResource("PanelAction"), ToolTip = "移除此条件" };
            chip.SetResourceReference(BackgroundProperty, "Brush.ButtonHoverBackground");
            chip.Click += (_, _) => SetFilter(tag, false);
            Filters.Children.Add(chip);
        }
        if (_filters.Count > 0)
        {
            if (Location.StartsWith(Global + "/") || Location.StartsWith(Project + "/"))
            {
                var resetPath = new Button { Content = "清除路径", Style = (Style)FindResource("PanelAction") };
                resetPath.Click += (_, _) =>
                {
                    string query = Search.Text;
                    Navigate(InProject ? Project : All);
                    Search.Text = query;
                };
                Filters.Children.Add(resetPath);
            }
            var clear = new Button { Content = "清空筛选", Style = (Style)FindResource("PanelAction") };
            clear.Click += (_, _) => { _filters.Clear(); Display(); };
            Filters.Children.Add(clear);
        }
        BuildTags();
    }

    internal void SetFilter(string tag, bool active)
    {
        if (active) _filters.Add(tag); else _filters.Remove(tag);
        if (Location == Quick) Navigate(All);
        else Display();
    }

    private void FilterTags(object sender, TextChangedEventArgs e) => BuildTags();

    private void BuildTags()
    {
        if (_pane != "标签") return;
        TagTree.Items.Clear();
        string query = TagQuery.Text.Trim();
        var nodes = new Dictionary<string, TreeViewItem>(StringComparer.OrdinalIgnoreCase);
        void Add(string tag)
        {
            if (nodes.ContainsKey(tag)) return;
            int split = query.Length > 0 ? -1 : tag.LastIndexOf('/');
            var header = new CheckBox { Content = tag[(split + 1)..], ToolTip = tag, IsChecked = _filters.Contains(tag),
                Margin = new Thickness(0,3,0,3) };
            header.Style = (Style)FindResource("PanelCheck");
            header.Click += (_, _) => SetFilter(tag, header.IsChecked == true);
            var node = new TreeViewItem { Header = header, IsExpanded = true };
            nodes[tag] = node;
            if (split < 0) TagTree.Items.Add(node);
            else
            {
                Add(tag[..split]);
                nodes[tag[..split]].Items.Add(node);
            }
        }
        var tags = _catalog.Notes.Where(n => n.Key.Folder == null || InProject)
            .SelectMany(n => n.Value.Tags).Distinct(StringComparer.OrdinalIgnoreCase).Order();
        foreach (var tag in tags)
            if (tag.Contains(query, StringComparison.CurrentCultureIgnoreCase)) Add(tag);
        TagHint.Text = nodes.Count == 0 ? "暂无匹配标签。选中图片后在详情中添加。" : "多选取交集，父标签包含下级。";
    }

    private async void UpdateDetails()
    {
        if (_pane != "详情") return;
        var entry = _selected.Count == 1 ? Entries.FirstOrDefault(i => _selected.Contains(i.Key)) : null;
        if (ReferenceEquals(_detail, entry) && entry != null) return;
        _editing = null;
        _detail = entry;
        int request = ++_detailRequest;
        Photo.Source = null;
        DetailTitle.ToolTip = entry?.Label;
        FileInfoText.ToolTip = entry?.Image?.RelativePath;
        SaveDetails.Visibility = entry?.Image == null ? Visibility.Collapsed : Visibility.Visible;
        DetailTitle.Text = entry?.DisplayName ?? (_selected.Count == 0 ? "请选择一张图片" : $"已选 {_selected.Count} 项，请单选图片");
        DetailBody.Visibility = entry?.Image == null ? Visibility.Collapsed : Visibility.Visible;
        if (entry?.Image is not { } image) return;
        bool project = Virtual(entry.Path);
        var value = _catalog.Get(image.Id, project ? image.Folder : null);
        var global = _catalog.Get(image.Id, null);
        TagLabel.Text = project ? "项目附加标签" : "全局标签";
        NoteLabel.Text = project ? "项目备注" : "全局简介";
        var key = new ResourceDrafts.Key(project ? _project : null, project ? image.Folder : "", image.Id);
        _editing = key;
        var fields = _drafts.Open(key, string.Join("，", value.Tags), value.Note);
        _loadingFields = true;
        try { TagsInput.Text = fields.Tags; NotesInput.Text = fields.Note; }
        finally { _loadingFields = false; }
        SaveDetails.Content = _drafts.Has(key) ? "保存属性 *" : "保存属性";
        Inherited.Text = project ? $"全局标签  {string.Join("，", global.Tags)}\n全局简介  {global.Note}" : "";
        Inherited.Visibility = project ? Visibility.Visible : Visibility.Collapsed;
        FileInfoText.Text = entry.Path;
        try
        {
            string info = await Task.Run(() => ResourceManager.Shared.Store.Describe(image));
            if (request != _detailRequest) return;
            FileInfoText.Text = entry.Path + "\n" + info;
            var preview = await ResourceManager.Shared.Cache.GetAsync(image.Id, 512);
            if (request == _detailRequest) Photo.Source = preview;
        }
        catch (Exception ex) { if (request == _detailRequest) FileInfoText.Text += "\n" + ex.Message; }
    }

    private async void SaveAnnotation(object sender, RoutedEventArgs e)
    {
        if (_detail is not { Image: { } image } entry || _editing is not { } key) return;
        var project = Virtual(entry.Path) ? _project : null;
        if (Virtual(entry.Path) && project == null) return;
        SaveDetails.IsEnabled = false;
        try
        {
            string tags = TagsInput.Text, note = NotesInput.Text;
            var value = Annotation.Parse(tags, note);
            await Task.Run(() => ResourceManager.Shared.Store.Annotate(project, image, value));
            _drafts.Saved(key, tags, note);
            await ReloadAsync("已保存属性");
        }
        catch (Exception ex) { Status.Text = ex.Message; }
        finally { SaveDetails.IsEnabled = true; }
    }
}
