using ConceptCanvas.Dialogs;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using FontFamily = System.Windows.Media.FontFamily;

namespace ConceptCanvas.ResourceManagement;

public partial class ResourcePageView
{
    internal const string Pending = ResourcePaths.Pending, Bin = "回收站", Versions = "历史版本";
    private bool _quickCollapsed;
    private int _feed;
    private string? _type;
    private readonly Dictionary<Key,Button> _tools = [];
    private readonly List<TreeViewItem> _shortcuts = [];
    internal static bool IsPending(string path) => path == Pending || path.StartsWith(Pending + "/");
    internal static bool Reserved(string path) => LibraryRoot.Reserved(path);
    internal static string FromStorage(string path) => ResourcePaths.FromStorage(path);
    private static string VisiblePath(string path) => IsPending(path) ? Pending : path;
    private string Picture => FromStorage(BrowserPreferences.Current.PictureFolder);
    private string[] DefaultPlaces => [Picture, Global+"/默认资源/文档", Global+"/默认资源/音乐", Global+"/默认资源/视频", Pending, Bin, Versions];
    private bool IsDefault(string path) => DefaultPlaces.Contains(path);
    private static bool Hidden(string path) => BrowserPreferences.Current.HiddenDefaults?.Contains(path) == true;
    private string RecentKey(string path) => (Virtual(path) ? _project : "") + "|" + path;

    private void RememberFolder(string path)
    {
        var prefs = BrowserPreferences.Current;
        var recent = prefs.RecentPaths ?? [];
        if (Writable(path) && path is not (Project or Global) && !IsPinned(path) && prefs.RecentLimit > 0)
            recent = recent.Prepend(RecentKey(path)).Distinct().Take(Math.Max(100, prefs.RecentLimit)).ToArray();
        BrowserPreferences.Save(prefs with { RecentPaths = recent, Location = path,
            Project = InProject ? _project : null, FlatPaths = true });
        BuildShortcuts();
    }

    private void ToggleDefault(string path, bool pinned)
    {
        try
        {
            var prefs = BrowserPreferences.Current;
            var hidden = (prefs.HiddenDefaults ?? []).ToHashSet();
            if (pinned) hidden.Remove(path); else hidden.Add(path);
            BrowserPreferences.Save(prefs with { HiddenDefaults = hidden.ToArray() });
            BuildShortcuts();
        }
        catch (Exception ex) { Status.Text = ex.Message; }
    }

    private IEnumerable<string> Shortcuts()
    {
        var ranks = (BrowserPreferences.Current.PinOrder ?? []).Distinct().Select((key,index) => (key,index))
            .ToDictionary(p => p.key,p => p.index);
        return AvailablePlaces().OrderBy(path => !IsPinned(path) ? int.MaxValue :
            ranks.GetValueOrDefault(RecentKey(path),int.MaxValue - 1));
    }

    private IEnumerable<string> AvailablePlaces()
    {
        var used = new HashSet<string>();
        foreach (string path in DefaultPlaces)
            if ((path == Bin || _nodes.ContainsKey(path)) && !Hidden(path) && used.Add(path)) yield return path;
        foreach (var (project, folder) in _catalog.Pins)
        {
            string path = project ? Project + (folder.Length == 0 ? "" : "/" + folder) : FromStorage(folder);
            if (!IsPending(path) && !IsDefault(path) && _nodes.ContainsKey(path) && used.Add(path)) yield return path;
        }
        var prefs = BrowserPreferences.Current;
        int left = prefs.RecentLimit;
        foreach (string key in prefs.RecentPaths ?? [])
        {
            if (left <= 0) break;
            string path = key[(key.IndexOf('|')+1)..];
            if (key != RecentKey(path) || !_nodes.ContainsKey(path) || !used.Add(path)) continue;
            yield return path;
            left--;
        }
    }

    private static TextBlock Glyph(string code, int size) => new()
    {
        Text = code, FontSize = size, FontFamily = new FontFamily("Segoe MDL2 Assets"),
        VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0,0,9,0)
    };

    private (string,bool)[] _shortcutState = [];
    private void BuildShortcuts()
    {
        if (Tree.Items.Count == 0) return;
        var paths = Shortcuts().ToArray();
        var layout = paths.Select(p => (p,IsPinned(p))).ToArray();
        if (_shortcuts.Count > 0 && Tree.Items.Contains(_shortcuts[0]) && _shortcutState.SequenceEqual(layout)) return;
        _shortcutState = layout;
        bool before = _building;
        _building = true;
        foreach (var item in _shortcuts) Tree.Items.Remove(item);
        _shortcuts.Clear();
        Places.Children.Clear();
        void Row(TreeViewItem item)
        {
            Tree.Items.Insert(1 + _shortcuts.Count,item);
            _shortcuts.Add(item);
        }
        void Line()
        {
            var rule = new Border { Height = 1, Margin = new Thickness(0,5,4,5) };
            rule.SetResourceReference(BackgroundProperty,"Brush.TabStripBorder");
            Row(new TreeViewItem { Header = rule, Focusable = false, IsHitTestVisible = false,
                HorizontalContentAlignment = HorizontalAlignment.Stretch });
        }
        Line();
        foreach (var path in paths)
        {
            bool pinned = IsPinned(path);
            string glyph = path == Versions ? "\uE81C" : path == Bin ? "\uE74D" : path == Pending ? "\uE896" : path == Picture ? "\uEB9F" :
                path == Global+"/默认资源/音乐" ? "\uE8D6" : path == Global+"/默认资源/视频" ? "\uE714" :
                path == Global+"/默认资源/文档" ? "\uE8A5" : "\uE838";
            string label = NameOf(path);
            string hint = path == Versions ? "替换与合并备份" : path == Bin ? "已删除的资源" : path == Pending ? "暂存原图" : NameOf(ParentPath(path));
            var header = new StackPanel { Orientation = Orientation.Horizontal };
            header.Children.Add(Glyph(glyph,14));
            header.Children.Add(new TextBlock { Text = label });
            if (pinned) { var pin = Glyph("\uE718",11); pin.Margin = new Thickness(8,0,0,0); header.Children.Add(pin); }
            var node = new TreeViewItem { Header = header, ToolTip = path, Padding = new Thickness(3,5,3,5) };
            System.Windows.Point? press = null;
            node.PreviewMouseLeftButtonDown += (_,e) => { press = e.GetPosition(Tree); e.Handled = true; };
            node.PreviewMouseLeftButtonUp += (_,e) =>
            {
                if (press == null) return;
                press = null;
                e.Handled = true;
                Navigate(path);
            };
            node.MouseLeave += (_,_) => press = null;
            if (pinned)
            {
                const string format = "ConceptCanvas.PinnedDirectory";
                node.MouseMove += (_,e) =>
                {
                    if (press is not { } start || e.LeftButton != MouseButtonState.Pressed ||
                        (e.GetPosition(Tree) - start).Length < SystemParameters.MinimumVerticalDragDistance) return;
                    press = null;
                    DragDrop.DoDragDrop(node, new System.Windows.DataObject(format,path),DragDropEffects.Move);
                };
                node.AllowDrop = true;
                node.PreviewDragOver += (_,e) =>
                {
                    if (!e.Data.GetDataPresent(format)) return;
                    e.Handled = true;
                    e.Effects = DragDropEffects.Move;
                };
                node.PreviewDrop += (_,e) =>
                {
                    if (e.Data.GetData(format) is not string from) return;
                    e.Handled = true;
                    var order = Shortcuts().Where(IsPinned).ToList();
                    if (path == from || !order.Remove(from)) return;
                    order.Insert(order.IndexOf(path) + (e.GetPosition(node).Y > node.ActualHeight / 2 ? 1 : 0),from);
                    try
                    {
                        BrowserPreferences.Save(BrowserPreferences.Current with { PinOrder = order.Select(RecentKey).ToArray() });
                        BuildShortcuts();
                    }
                    catch (Exception ex) { Status.Text = ex.Message; }
                };
            }
            node.KeyDown += (_,e) => { if (e.Key == Key.Enter) { e.Handled = true; Navigate(path); } };
            Row(node);
            var tile = new StackPanel { Orientation = Orientation.Horizontal };
            var icon = Glyph(glyph,23);
            icon.SetResourceReference(ForegroundProperty, "Brush.TabHighlight");
            tile.Children.Add(icon);
            var lines = new StackPanel { Width = 139 };
            lines.Children.Add(new TextBlock { Text = label, TextTrimming = TextTrimming.CharacterEllipsis });
            var subtitle = new TextBlock { Text = (pinned ? "已固定 · " : "") + hint, FontSize = 11, TextTrimming = TextTrimming.CharacterEllipsis };
            subtitle.SetResourceReference(ForegroundProperty,"Brush.TextSecondary");
            lines.Children.Add(subtitle);
            tile.Children.Add(lines);
            var jump = new Button { Content = tile, ToolTip = path, Style = (Style)FindResource("PanelAction"),
                Height = 54, HorizontalContentAlignment = HorizontalAlignment.Left };
            jump.Click += (_,_) => Navigate(path);
            Places.Children.Add(jump);
            foreach (var control in new Control[] { node, jump })
            {
                if (Writable(path)) AttachDestination(control, () => path);
                var menu = PanelMenu.Create();
                var pin = PanelMenu.Item(pinned ? "取消固定" : "固定到快速访问");
                pin.Click += (_,_) => PinFolder(path,!pinned);
                menu.Items.Add(pin);
                control.ContextMenu = menu;
            }
        }
        if (_shortcuts.Count > 1) Line();
        _building = before;
    }

    private const string ImportLog = "导入历史";
    private bool InArchive => Location is Bin or Versions or ImportLog;

    private void ShowArchive()
    {
        BrowserContent.Visibility = PageStatus.Visibility = InArchive ? Visibility.Collapsed : Visibility.Visible;
        ArchiveHost.Visibility = InArchive ? Visibility.Visible : Visibility.Collapsed;
        SortAction.IsEnabled = FilterTool.IsEnabled = DetailsTool.IsEnabled = !InArchive;
        if (!InArchive) { ArchiveHost.Content = null; return; }
        if (Location == ImportLog)
        {
            if (ArchiveHost.Content is not ImportLogPane log)
            {
                log = new ImportLogPane(ResourceManager.Shared,(plan,items) => RunImport([],Location,retry:plan,items:items),
                    path => Navigate(path));
                ArchiveHost.Content = log;
            }
            log.Filter(Search.Text);
            return;
        }
        if (ArchiveHost.Content is not ArchivePane pane || pane.Tag as string != Location)
        {
            pane = new ArchivePane(ResourceManager.Shared, versions: Location == Versions) { Tag = Location };
            ArchiveHost.Content = pane;
        }
        pane.Filter(Search.Text);
    }

    private void ToggleQuick(object sender, RoutedEventArgs e)
    {
        bool hide = QuickScroll.Visibility == Visibility.Visible;
        QuickScroll.Visibility = hide ? Visibility.Collapsed : Visibility.Visible;
        _quickCollapsed = hide;
        QuickToggle.Content = hide ? "›  快速访问" : "⌄  快速访问";
    }

    private void InitExplorer()
    {
        foreach (string label in new[] { "最近使用", "最近导入", "引用排行" })
        {
            int index = Feeds.Children.Count;
            var button = new Button { Content = label, Margin = new Thickness(0,0,5,3), Padding = new Thickness(10,3,10,3) };
            button.Click += (_,_) => { _feed = index; _order = 0; Display(); };
            Feeds.Children.Add(button);
        }
        void DividerLine()
        {
            var line = new Border { Width = 1, Margin = new Thickness(5,5,5,5) };
            line.SetResourceReference(BackgroundProperty, "Brush.TabStripBorder");
            EditTools.Children.Add(line);
        }
        DividerLine();
        _tools[Key.N] = NewTool;
        foreach (var (key,icon,tip) in new[] { (Key.X,"Cut","剪切 (Ctrl+X)"), (Key.C,"Copy","复制 (Ctrl+C)"),
            (Key.V,"Paste","粘贴 (Ctrl+V)"), (Key.F2,"Rename","重命名 (F2)"), (Key.Delete,"Delete","删除 (Delete)") })
        {
            var button = new Button { Content = FindResource("Icon.Resource"+icon),
                Style = (Style)FindResource("BrowserIcon"), ToolTip = tip };
            System.Windows.Automation.AutomationProperties.SetName(button,tip);
            _tools[key] = button;
            EditTools.Children.Add(button);
        }
        DividerLine();
        foreach (var (key,button) in _tools)
        {
            ToolTipService.SetShowOnDisabled(button,true);
            button.Click += (_,_) =>
            {
                if (key == Key.N) { NewMenu(NewTool); return; }
                if (!_busy) FileCommands(Location, SelectedEntries()).FirstOrDefault(c => c.Key == key && c.Enabled)?.Execute();
            };
        }
        IsKeyboardFocusWithinChanged += (_,_) => RefreshTools();
    }

    private void RefreshTools()
    {
        var commands = FileCommands(Location,SelectedEntries()).Where(c => c.Enabled).ToDictionary(c => c.Key);
        foreach (var (key,button) in _tools)
        {
            button.IsEnabled = !_busy && commands.ContainsKey(key);
            if (key == Key.Delete) button.ToolTip = (commands.GetValueOrDefault(key)?.Label ?? "删除") + " (Delete)";
            button.Opacity = button.IsEnabled ? 1 : .38;
        }
    }

    private readonly Dictionary<string,string> _typeCache = new(StringComparer.OrdinalIgnoreCase);
    private bool MatchType(Entry entry)
    {
        if (_type == null || entry.Folder) return true;
        string extension = entry.Extension;
        if (!_typeCache.TryGetValue(extension, out var name))
            _typeCache[extension] = name = BrowserPreferences.TypeOf(extension);
        return name == _type;
    }

    internal void SetResourceType(string? type)
    {
        _type = type;
        Display();
    }

    private string FilterSummary()
    {
        if (InArchive || _type == null && _filters.Count == 0) return "筛选";
        var parts = new List<string>();
        if (_type != null) parts.Add("类型 · " + _type);
        if (_filters.Count > 0) parts.Add("标签 · " + string.Join("、",_filters.Order()));
        return string.Join("\n",parts);
    }

    private void FilterMenu(object sender, RoutedEventArgs e)
    {
        var menu = PanelMenu.Create((Button)sender);
        var tags = PanelMenu.Item("按标签筛选…", check: _pane == "标签");
        tags.Click += (_,_) => ToggleTags(sender,e);
        menu.Items.Add(tags);
        foreach (string tag in _filters.Order())
        {
            var remove = PanelMenu.Item("移除标签条件 · " + tag);
            remove.Click += (_,_) => SetFilter(tag,false);
            menu.Items.Add(remove);
        }
        if (_filters.Count > 0 && (Location.StartsWith(Global + "/") || Location.StartsWith(Project + "/")))
        {
            var resetPath = PanelMenu.Item("清除路径");
            resetPath.Click += (_,_) =>
            {
                string query = Search.Text;
                Navigate(InProject ? Project : All);
                Search.Text = query;
            };
            menu.Items.Add(resetPath);
        }
        var clear = PanelMenu.Item("清空筛选", _filters.Count > 0 || _type != null);
        clear.Click += (_,_) => { _filters.Clear(); _type = null; Display(); };
        menu.Items.Add(clear);
        menu.Items.Add(new Separator());
        foreach (string label in BrowserPreferences.Groups().Keys.Prepend("全部类型").Append("其他"))
        {
            string? type = label == "全部类型" ? null : label;
            var item = PanelMenu.Item(label,check: type == _type);
            item.Click += (_,_) => SetResourceType(type);
            menu.Items.Add(item);
        }
        menu.IsOpen = true;
    }

    private string Describe(Entry entry)
    {
        if (entry.Text != null) return VisiblePath(entry.Path) + "   ·   " + BrowserPreferences.TypeOf(entry.Extension);
        var image = entry.Image!;
        var usage = _catalog.Usage.GetValueOrDefault(image.Id);
        string source = image.Alias.Length > 0 && image.Name != image.Alias ? $"原名 {image.Name}   ·   " : "";
        return $"{source}{VisiblePath(entry.Path)}   ·   {image.Width} × {image.Height}   ·   {usage.Canvases} 个画布 / {usage.Uses} 次放置";
    }

    private void RenderHome()
    {
        bool filtering = Search.Text.Trim().Length != 0 || _filters.Count > 0;
        Overview.Visibility = Location is Home or Pending ? Visibility.Visible : Visibility.Collapsed;
        QuickToggle.Visibility = Location == Home && !filtering ? Visibility.Visible : Visibility.Collapsed;
        QuickScroll.Visibility = QuickToggle.Visibility == Visibility.Visible && !_quickCollapsed
            ? Visibility.Visible : Visibility.Collapsed;
        Feeds.Visibility = QuickToggle.Visibility;
        FeedHint.Text = Location == Pending ? "待整理    ·    请选择文件，剪切到全局资源库内的目标目录。" :
            filtering ? "全部资源中的搜索结果" : new[] { "最近预览或插入画布的资源", "按资源首次入库顺序排列", "按已知引用画布数、放置次数排序" }[_feed];
        if (_order != 0 && Location == Home) FeedHint.Text = _order switch { 1 => "名称升序", 2 => "名称降序", 3 => "文件类型", 4 => "分辨率从高到低", _ => "画布引用从多到少" };
        for (int i=0;i<Feeds.Children.Count;i++)
            ((Button)Feeds.Children[i]).Style = (Style)FindResource(i == _feed ? "PrimaryAction" : "PanelAction");
        bool active = !InArchive && (_type != null || _filters.Count > 0);
        FilterTool.Content = !active ? "筛选 ▾" : _filters.Count == 0 && _type is { Length: <= 3 } ? _type + " ▾" : "筛选 •";
        string summary = FilterSummary();
        FilterTool.ToolTip = summary;
        System.Windows.Automation.AutomationProperties.SetHelpText(FilterTool,summary);
        if (active)
        {
            FilterTool.SetResourceReference(BackgroundProperty,"Brush.ButtonPressedBackground");
            FilterTool.SetResourceReference(ForegroundProperty,"Brush.TabHighlight");
        }
        else
        {
            FilterTool.ClearValue(BackgroundProperty);
            FilterTool.ClearValue(ForegroundProperty);
        }
    }
}
