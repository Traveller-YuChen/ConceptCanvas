using ConceptCanvas.Dialogs;
using ConceptCanvas.CanvasEditor;
using ConceptCanvas.Shell;
using ConceptCanvas.Tabs;
using ConceptCanvas.Workspace;
using Microsoft.Win32;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;

namespace ConceptCanvas.ResourceManagement;

internal sealed class ResourcePageController(Guid id, PageState state)
    : PageControllerBase(id, state, new ResourcePageView(), "资源管理器");

public partial class ResourcePageView : UserControl
{
    internal const string Quick = "快捷访问", Recent = "最近使用";
    internal const string Home = "主页", Global = ResourcePaths.Global, Project = "项目资源库", All = "全部资源";
    internal record Entry(string Label, string Path, ImageResource? Image = null, ResourceStore.Document? Text = null)
    {
        internal string DisplayName => Image is { Name.Length: 0, Alias.Length: 0 }
            ? "图片 " + Image.Id.ToString("N")[..8] + Image.Extension : Label;
        internal bool Folder => Image == null && Text == null;
        internal string Key => Path + "/" + (Text == null ? Image?.Id.ToString() : "doc-" + Text.Id);
        internal string Extension => Text == null ? Image?.Extension ?? "" : System.IO.Path.GetExtension(Text.Name);
    }
    internal record Position(string Location, string? ProjectRoot, string Query, string[] Backward,
        string[] Ahead, string[] Selected, double Offset, bool List, double Size, int Order, string[] Tags, string Pane, int Feed = 0, string? Type = null, bool Folded = false, SearchOrigin? Origin = null, bool Recursive = true);

    private MainWindowViewModel? _shell;
    private string? _project;
    private int _generation, _order;
    private bool _building, _folderList, _started;
    private bool _overviewList = true;
    private bool _list
    {
        get => Searching ? _resultList : Location is Home or Pending ? _overviewList : _folderList;
        set { if (Searching) _resultList = value; else if (Location is Home or Pending) _overviewList = value; else _folderList = value; }
    }
    private readonly ResourceNavigation _navigation = new();
    private readonly Dictionary<string, TreeViewItem> _nodes = [];
    private string[] _folders = [];
    private readonly List<Entry> _files = [];
    private readonly DispatcherTimer _refresh = new() { Interval = TimeSpan.FromMilliseconds(160) };
    internal string Location { get; private set; } = Home;
    internal List<Entry> Entries { get; private set; } = [];
    private bool InProject => Location == Project || Location.StartsWith(Project + "/");
    internal TabItemModel? TargetCanvas => _shell?.LastCanvas is { } tab && _shell.TabManager.Tabs.Contains(tab)
        ? tab : _shell?.TabManager.Tabs.FirstOrDefault(t => t.Definition == PageDefinition.Canvas);

    public ResourcePageView()
    {
        InitializeComponent();
        _refresh.Tick += RefreshPage;
        Tree.SetValue(VirtualizingPanel.IsVirtualizingProperty, true);
        Tree.SetValue(VirtualizingPanel.VirtualizationModeProperty, VirtualizationMode.Recycling);
        SizeChanged += (_, _) => FitBrowser();
        Search.TextChanged += (_, _) =>
        {
            ClearSearch.Visibility = Search.Text.Length == 0 ? Visibility.Collapsed : Visibility.Visible;
            Placeholder.Visibility = Search.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
            if (!_building) SearchChanged();
        };
        ClearSearch.Click += (_, _) => { Search.Clear(); Search.Focus(); };
        Trail.MouseLeftButtonDown += (_, e) =>
        {
            if (e.OriginalSource == Trail || e.OriginalSource == Crumbs) { EditAddress(); e.Handled = true; }
        };
        Trail.SizeChanged += (_,_) => BuildCrumbs();
        PreviewKeyDown += BrowseKey;
        PreviewMouseDown += CommitOnOutsideClick;
        InitCards();
        InitExplorer();
        AttachDestination(Cards, () => Location);
        Cards.ContextMenuOpening += (_, e) =>
        {
            if (e.OriginalSource != Cards) return;
            e.Handled = true;
            ShowCommands(Cards, Location, []);
        };
        Cards.ContextMenu = PanelMenu.Create();
    }

    internal Position Snapshot() => new(Location, _project, Search.Text, _navigation.Backward, _navigation.Forward,
        _selected.ToArray(), IsLoaded ? Scroll.VerticalOffset : _lastOffset, _list, _size, _order, _filters.ToArray(), _pane, _feed, _type, _quickCollapsed, _returnView, _recursive);
    private double _lastOffset;

    internal Task RestoreAsync(Position state)
    {
        _building = true;
        _navigation.Reset();
        _selected.Clear();
        if (_project == state.ProjectRoot)
        {
            _filters.Clear();
            _filters.UnionWith(state.Tags);
            _pane = state.Pane;
            _feed = state.Feed;
            _type = state.Type;
            _quickCollapsed = state.Folded;
            QuickToggle.Content = _quickCollapsed ? "›  快速访问" : "⌄  快速访问";
            Location = state.Location;
            _returnView = state.Origin;
            _recursive = state.Recursive;
            Search.Text = state.Query;
            _navigation.Restore(state.Backward, state.Ahead);
            _selected.UnionWith(state.Selected);
        }
        _list = state.List;
        _order = state.Order;
        _size = state.Size;
        _building = false;
        return ReloadAsync(offset: state.Offset);
    }

    private async void EnterPage(object sender, RoutedEventArgs e)
    {
        if (_shell != null || Window.GetWindow(this)?.DataContext is not MainWindowViewModel shell) return;
        _shell = shell;
        BrowserPreferences.Changed += BrowseChanged;
        shell.ProjectChanged += ProjectChanged;
        ResourceManager.Shared.ImagesChanged += QueueRefresh;
        ResourceManager.Shared.Used += OnUsed;
        if (!_started)
        {
            var pref = BrowserPreferences.Current;
            _project = shell.ProjectRoot;
            if (pref.Project == null || pref.Project == _project)
            {
                Location = pref.Location ?? Home;
                if (!pref.FlatPaths && Location.StartsWith(Global + "/")) Location = FromStorage(Location[(Global.Length + 1)..]);
            }
            _started = true;
        }
        if (_project != shell.ProjectRoot) { ProjectChanged(); return; }
        await ReloadAsync(offset: _lastOffset);
    }

    private void LeavePage(object sender, RoutedEventArgs e)
    {
        if (_shell == null) return;
        _lastOffset = Scroll.VerticalOffset;
        _detailRequest++;
        _detail = null;
        BrowserPreferences.Changed -= BrowseChanged;
        _shell.ProjectChanged -= ProjectChanged;
        ResourceManager.Shared.ImagesChanged -= QueueRefresh;
        ResourceManager.Shared.Used -= OnUsed;
        _shell = null;
        _refresh.Stop();
        _generation++;
        EndNaming();
        ClearCards();
    }

    private void BrowseChanged()
    {
        _typeCache.Clear();
        _type = null;
        RefreshPage(this,EventArgs.Empty);
    }

    private void ProjectChanged()
    {
        ForgetHistory();
        _returnView = null;
        _filters.Clear();
        _catalog = new();
        _project = _shell?.ProjectRoot;
        _files.Clear();
        _folders = [];
        _nodes.Clear();
        Entries.Clear();
        ClearCards();
        _navigation.Reset();
        _selected.Clear();
        if (InProject) Location = _project == null ? Home : Project;
        EndNaming();
        Search.Clear();
        RefreshPage(this, EventArgs.Empty);
    }

    private void QueueRefresh() => Dispatcher.InvokeAsync(() =>
    {
        if (_shell == null || !Import.IsEnabled) return;
        _refresh.Stop();
        _refresh.Start();
    });

    private async void RefreshPage(object? sender, EventArgs e) => await ReloadAsync();

    internal async Task ReloadAsync(string? message = null, double? offset = null)
    {
        _refresh.Stop();
        if (_slot >= 0 && !_busy) return;
        if (ArchiveHost.Content is ArchivePane pane && !pane.Restoring && pane.IsEnabled) pane.Reload();
        int request = ++_generation;
        var project = _project;
        Status.Text = message ?? "";
        try
        {
            var store = ResourceManager.Shared.Store;
            string pictures = BrowserPreferences.Current.PictureFolder;
            var (files, folders, catalog) = await Task.Run(() =>
            {
                store.EnsurePictureFolder(pictures);
                var items = store.ListImages().Select(i => new Entry(i.Caption,
                    FromStorage(System.IO.Path.GetDirectoryName(i.RelativePath)!), i)).ToList();
                if (project != null)
                    items.AddRange(store.ListImages(project).Select(i => new Entry(i.Caption,
                        i.Folder.Length == 0 ? Project : Project + "/" + i.Folder, i)));
                items.AddRange(store.ListDocuments(null).Select(d => new Entry(d.Name,FromStorage(d.Directory),Text:d)));
                if (project != null)
                    items.AddRange(store.ListDocuments(project).Select(d => new Entry(d.Name,
                        string.IsNullOrEmpty(d.Folder) ? Project : Project + "/" + d.Folder,Text:d)));
                var paths = store.Folders(null).Where(p => !Reserved(p)).Select(FromStorage).ToList();
                if (project != null) paths.AddRange(store.Folders(project).Select(p => Project + "/" + p));
                return (items, paths.ToArray(), store.Catalog(project));
            });
            if (request != _generation) return;
            _files.Clear();
            _files.AddRange(files);
            _folders = folders;
            _catalog = catalog;
            BuildTree();
            while (!_nodes.ContainsKey(Location) && Location != Home) Location = ParentPath(Location);
            Display(offset ?? Scroll.VerticalOffset, keep: true);
            FitBrowser();
        }
        catch (Exception ex)
        {
            if (request != _generation) return;
            _files.Clear();
            _folders = [];
            BuildTree();
            Location = Home;
            Display();
            Status.Text = "读取失败 · " + ex.Message;
        }
    }

    internal static string ParentPath(string path)
    {
        int i = path.LastIndexOf('/');
        return i >= 0 ? path[..i] : Home;
    }
    internal static string NameOf(string path) => path[(path.LastIndexOf('/') + 1)..];

    private void BuildTree()
    {
        _building = true;
        var expanded = _nodes.Where(n => n.Value.IsExpanded).Select(n => n.Key).ToHashSet();
        Tree.Items.Clear();
        _nodes.Clear();
        void Add(string path)
        {
            if (_nodes.ContainsKey(path)) return;
            string parent = ParentPath(path);
            if (parent != Home && !IsPending(path)) Add(parent);
            var node = new TreeViewItem { Header = new TextBlock { Text = NameOf(path) }, ToolTip = path, Tag = path, Padding = new Thickness(4,5,4,5),
                IsExpanded = expanded.Contains(path) };
            node.SetResourceReference(ForegroundProperty, "Brush.TextPrimary");
            AttachDestination(node, () => path);
            node.ContextMenu = PanelMenu.Create();
            node.ContextMenuOpening += (_, e) =>
            {
                if (e.Handled) return;
                e.Handled = true;
                ShowCommands(node, path, [new Entry(NameOf(path), path)]);
            };
            _nodes.Add(path, node);
            if (path is Quick or Recent or All or Bin or Versions or ImportLog || IsPending(path)) return;
            (parent == Home ? Tree.Items : _nodes[parent].Items).Add(node);
        }
        Add(Home);
        Add(Quick);
        Add(Recent);
        Add(All);
        Add(Pending);
        Add(Bin);
        Add(Versions);
        Add(ImportLog);
        Add(Global);
        if (_project != null) Add(Project);
        foreach (var path in _folders) Add(path);
        foreach (var file in _files) if (!IsPending(file.Path)) Add(file.Path);
        BuildShortcuts();
        _building = false;
    }

    private void TreeChanged(object sender, RoutedPropertyChangedEventArgs<object> e)
    {
        if (!_building && e.NewValue is TreeViewItem { Tag: string path }) Navigate(path);
    }

    internal void Navigate(string path, bool history = true)
    {
        if (_slot >= 0 && !_busy) { FinishThen(() => Navigate(path,history)); return; }
        if (_slot >= 0 && _busy) { _afterName = () => Navigate(path,history); return; }
        path = path.Trim().Replace('\\','/').Trim('/');
        if (ArchiveHost.Content is ArchivePane { Restoring: true }) return;
        if (IsPending(path)) path = Pending;
        if (!_nodes.ContainsKey(path)) { Status.Text = "找不到目录 · " + path; return; }
        if (_returnView is {} origin)
        {
            _returnView = null;
            _order = origin.Order;
            _size = origin.Size;
        }
        if (InArchive != (path is Bin or Versions or ImportLog)) _pane = "";
        if (history && path != Location) _navigation.Visit(Location);
        Location = path;
        _building = true;
        Search.Clear();
        _building = false;
        Status.Text = "";
        EndNaming();
        Display();
        FitBrowser();
        try { RememberFolder(path); }
        catch (Exception ex) { Status.Text = "位置未保存 · " + ex.Message; }
    }

    private void Travel(bool forward)
    {
        if (Searching && !forward) { EndSearch(); return; }
        if (_slot >= 0)
        {
            if (!_busy) FinishThen(() => Travel(forward));
            return;
        }
        if (_navigation.Move(Location, forward, _nodes.ContainsKey) is string path) Navigate(path, false);
        else UpdateAddress();
    }

    private void GoBack(object sender, RoutedEventArgs e) => Travel(false);
    private void GoForward(object sender, RoutedEventArgs e) => Travel(true);
    private void GoUp(object sender, RoutedEventArgs e) => Navigate(ParentPath(Location));

    private void UpdateAddress()
    {
        Back.IsEnabled = Searching || _navigation.CanGoBack;
        Forward.IsEnabled = _navigation.CanGoForward;
        Up.IsEnabled = Location != Home;
        _building = true;
        var selected = Tree.SelectedItem as TreeViewItem;
        if (selected != null && selected.Tag as string != Location) selected.IsSelected = false;
        if (_nodes.TryGetValue(Location, out var node) && node.IsVisible)
        {
            double top = node.TranslatePoint(new System.Windows.Point(), Tree).Y;
            if (top >= 0 && top + 24 <= Tree.ActualHeight) node.IsSelected = true;
        }
        _building = false;
        BuildCrumbs();
        ShortName.Text = NameOf(Location);
        ShortPath.ToolTip = Trail.ToolTip = Location;
        Placeholder.Text = Location == Home ? "搜索全部资源" : $"在「{NameOf(Location)}」中搜索";
        Search.ToolTip = Placeholder.Text;
    }

    private void BuildCrumbs()
    {
        Crumbs.Children.Clear();
        if (Trail.ActualWidth <= 0) return;
        var paths = new List<string> { Home };
        if (Location != Home)
            foreach (string part in Location.Split('/'))
                paths.Add(paths.Count == 1 ? part : paths[^1] + "/" + part);

        // Reserve an editable area even when the current folder name is very long.
        double available = Math.Max(1, Trail.ActualWidth - 26);
        var groups = paths.Select(Crumb).ToArray();
        foreach (var group in groups) group.Measure(new System.Windows.Size(double.PositiveInfinity,36));
        double total = groups.Sum(g => g.DesiredSize.Width);
        if (total <= available)
        {
            foreach (var group in groups) Crumbs.Children.Add(group);
            return;
        }
        int first = 0;
        if (groups.Length > 1 && available >= 80)
        {
            if (available >= 186 && groups.Length > 2)
            {
                Crumbs.Children.Add(groups[0]);
                available -= groups[0].DesiredSize.Width;
                first = 1;
            }
            int last = groups.Length-1;
            double budget = available - 36 - groups[last].DesiredSize.Width;
            while (last > first+1 && groups[last-1].DesiredSize.Width <= budget)
                budget -= groups[--last].DesiredSize.Width;
            var hidden = paths.GetRange(first,last-first);
            var more = new Button { Content = "…", Width = 34, Padding = new Thickness(0),
                Style = (Style)FindResource("PanelAction"), ToolTip = "上级目录" };
            more.Click += (_,_) =>
            {
                var menu = PanelMenu.Create(more);
                foreach (string path in hidden)
                {
                    var item = PanelMenu.Item(NameOf(path));
                    item.ToolTip = path;
                    item.Click += (_,_) => Navigate(path);
                    menu.Items.Add(item);
                }
                menu.IsOpen = true;
            };
            Crumbs.Children.Add(more);
            available -= 36;
            for (int i=last; i<groups.Length-1; i++)
            {
                Crumbs.Children.Add(groups[i]);
                available -= groups[i].DesiredSize.Width;
            }
        }
        var current = groups[^1];
        ((Button)current.Children[0]).MaxWidth = Math.Max(1,available - (current.Children.Count>1 ? 26 : 0));
        Crumbs.Children.Add(current);
    }

    private StackPanel Crumb(string path)
    {
        var group = new StackPanel { Orientation = Orientation.Horizontal };
        var button = path == Home && Location != Home ?
            new Button { Content = FindResource("Icon.Home"), Style = (Style)FindResource("PanelIconAction"), ToolTip = path } :
            new Button { Content = new TextBlock { Text = NameOf(path), TextTrimming = TextTrimming.CharacterEllipsis },
                ToolTip = path, Padding = new Thickness(5,0,5,0), Style = (Style)FindResource("PanelAction") };
        button.Click += (_, _) => Navigate(path);
        group.Children.Add(button);
        if (_nodes.Keys.Any(p => p != Home && ParentPath(p) == path))
        {
            var more = new Button { Style = (Style)FindResource("PanelIconAction"), Width=26, Height=32,
                Content = FindResource("Icon.Next"), ToolTip = "浏览下级目录" };
            more.Click += (_, _) => FolderMenu(more,path);
            group.Children.Add(more);
        }
        return group;
    }

    private void FolderMenu(Button button, string? parent)
    {
        var menu = PanelMenu.Create(button);
        foreach (string path in _nodes.Keys.Where(p => p is not (Quick or Recent))
            .Where(p => parent == null || p != Home && ParentPath(p) == parent)
            )
        {
            var item = PanelMenu.Item(parent == null ? path : NameOf(path));
            item.Click += (_, _) => Navigate(path);
            menu.Items.Add(item);
        }
        menu.IsOpen = true;
    }

    private void EditShortPath(object sender, RoutedEventArgs e) => EditAddress();

    private void EditAddress()
    {
        Address.Text = Location;
        Address.Visibility = Visibility.Visible;
        Address.Focus();
        Address.SelectAll();
    }

    private void HideAddress(object sender, RoutedEventArgs e) => Address.Visibility = Visibility.Collapsed;

    private void AddressKey(object sender, System.Windows.Input.KeyEventArgs e)
    {
        if (e.Key is not (System.Windows.Input.Key.Enter or System.Windows.Input.Key.Escape)) return;
        e.Handled = true;
        if (e.Key == System.Windows.Input.Key.Enter) Navigate(Address.Text);
        Address.Visibility = Visibility.Collapsed;
        if (InArchive) Search.Focus(); else Cards.Focus();
    }

    private bool _hideTree;
    private void ToggleFolders(object sender, RoutedEventArgs e)
    {
        if (ActualWidth - InspectorWidth.Width.Value < 540) FolderMenu((Button)sender, null);
        else { _hideTree = !_hideTree; FitBrowser(); }
    }

    private void FitBrowser()
    {
        FitInspector();
        var layout = new ResourceBrowserLayout(ActualWidth, InspectorWidth.Width.Value, _hideTree, _list);
        Divider.Visibility = Tree.Visibility = layout.Tree;
        TreeWidth.MinWidth = layout.Tree == Visibility.Visible ? 132 : 0;
        TreeWidth.MaxWidth = layout.MaxTreeWidth;
        if (layout.MaxTreeWidth == 0 || TreeWidth.Width.Value == 0)
            TreeWidth.Width = new GridLength(Math.Min(182, layout.MaxTreeWidth));
        ShortPath.Visibility = layout.More;
        Trail.Visibility = Searching ? Visibility.Collapsed : layout.Tools;
        if (Searching) ShortPath.Visibility = Visibility.Collapsed;
        SearchTitle.Visibility = Searching ? Visibility.Visible : Visibility.Collapsed;
        SearchTitle.Text = $"“{NameOf(Location)}”中的搜索结果";
        SearchTitle.ToolTip = Location;
        ExitSearch.Visibility = SearchOptions.Visibility = Searching && ActualWidth >= 865 ? Visibility.Visible : Visibility.Collapsed;
        ShortName.MaxWidth = Math.Max(16, ActualWidth - 110);
        Forward.Visibility = layout.Forward;
        Refresh.Visibility = layout.Refresh;
        if (InArchive)
        {
            Inspector.Visibility = DetailGrip.Visibility = Visibility.Collapsed;
            InspectorWidth.MinWidth = 0;
            InspectorWidth.Width = new GridLength(0);
        }
        bool wide = ActualWidth >= 740;
        DetailsTool.Visibility = wide ? Visibility.Visible : Visibility.Collapsed;
        SmallDetails.Visibility = wide ? Visibility.Collapsed : Visibility.Visible;
        FilterTool.Visibility = ActualWidth >= 370 ? Visibility.Visible : Visibility.Collapsed;
        EditTools.Visibility = ActualWidth >= 660 ? Visibility.Visible : Visibility.Collapsed;
        NewTool.Visibility = ActualWidth >= 305 ? Visibility.Visible : Visibility.Collapsed;
        SortAction.Visibility = ViewAction.Visibility = ActualWidth >= 242 ? Visibility.Visible : Visibility.Collapsed;
        QuickScroll.MaxHeight = Math.Max(50, ActualHeight * .30);
        SearchBar.Width = wide ? Math.Clamp(ActualWidth * .27, 200, 390) : double.NaN;
        Import.Content = ActualWidth < 180 ? "导入" : "导入 ▾";
        Import.Padding = new Thickness(ActualWidth < 180 ? 2 : 6,0,ActualWidth < 180 ? 2 : 6,0);
        Grid.SetRow(SearchBar, !wide ? 1 : 0);
        Grid.SetColumn(SearchBar, !wide ? 0 : 1);
        Grid.SetColumnSpan(SearchBar, !wide ? 2 : 1);
        SearchBar.Margin = !wide ? new Thickness(0, 4, 0, 0) : new Thickness(4, 0, 4, 0);
    }

    private void MoreMenu(object sender, RoutedEventArgs e)
    {
        var menu = PanelMenu.Create(MoreActions);
        void Add(string name, Action run)
        {
            var item = PanelMenu.Item(name);
            item.Click += (_, _) => run();
            menu.Items.Add(item);
        }
        if (Searching && ExitSearch.Visibility != Visibility.Visible)
        {
            Add("搜索选项", () => ChooseScope(MoreActions,e));
            Add("关闭搜索", () => EndSearch());
        }
        if (NewTool.Visibility != Visibility.Visible && NewTool.IsEnabled) Add("新建", () => NewMenu(MoreActions));
        if (EditTools.Visibility != Visibility.Visible && !InArchive)
            foreach (var command in FileCommands(Location,SelectedEntries()).Where(c => c.Key != System.Windows.Input.Key.N && c.Enabled))
                Add(command.Label,command.Execute);
        if (ViewAction.Visibility != Visibility.Visible) Add("查看", () => ViewMenu(MoreActions, e));
        if (!InArchive && SortAction.Visibility != Visibility.Visible) Add("排序", () => SortMenu(MoreActions,e));
        if (!InArchive && FilterTool.Visibility != Visibility.Visible) Add(_type == null && _filters.Count == 0 ? "筛选" : "筛选 •", () => FilterMenu(MoreActions,e));
        if (Forward.Visibility != Visibility.Visible && Forward.IsEnabled) Add("前进", () => GoForward(sender,e));
        if (Refresh.Visibility != Visibility.Visible) Add("刷新", () => RefreshPage(sender,e));
        if (menu.Items.Count > 0) menu.Items.Add(new Separator());
        if (!InArchive) { AddHistory(menu); menu.Items.Add(new Separator()); }
        AddImportActions(menu,true);
        menu.Items.Add(new Separator());
        Add("全部资源", () => Navigate(All));
        foreach (string place in DefaultPlaces.Where(p => _nodes.ContainsKey(p) && Hidden(p)))
            Add($"固定「{NameOf(place)}」", () => ToggleDefault(place,true));
        menu.IsOpen = true;
    }
}
