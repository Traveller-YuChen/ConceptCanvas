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
    internal const string Home = "主页", Global = "全局资源库", Project = "项目资源库", All = "全部资源";
    internal record Entry(string Label, string Path, ImageResource? Image = null)
    {
        internal string DisplayName => Image is { Name.Length: 0, Alias.Length: 0 }
            ? "图片 " + Image.Id.ToString("N")[..8] + Image.Extension : Label;
        internal string Key => Path + "/" + Image?.Id;
    }
    internal record Position(string Location, string? ProjectRoot, string Query, string[] Backward,
        string[] Ahead, string[] Selected, double Offset, bool List, double Size, int Order, ClipboardItems? Clipboard, string[] Tags, string Pane);

    private MainWindowViewModel? _shell;
    private string? _project;
    private int _generation, _order;
    private bool _building, _list, _started;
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
            Placeholder.Visibility = Search.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
            if (!_building) Display();
        };
        Crumbs.MouseLeftButtonDown += (_, e) => { if (e.OriginalSource == Crumbs) EditAddress(); };
        PreviewKeyDown += BrowseKey;
        InitCards();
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
        _selected.ToArray(), IsLoaded ? Scroll.VerticalOffset : _lastOffset, _list, Scale.Value, _order, _clipboard, _filters.ToArray(), _pane);
    private double _lastOffset;

    internal Task RestoreAsync(Position state)
    {
        _building = true;
        _navigation.Reset();
        _selected.Clear();
        if (_project == state.ProjectRoot)
        {
            _clipboard = state.Clipboard;
            _filters.Clear();
            _filters.UnionWith(state.Tags);
            _pane = state.Pane;
            Location = state.Location;
            Search.Text = state.Query;
            _navigation.Restore(state.Backward, state.Ahead);
            _selected.UnionWith(state.Selected);
        }
        _list = state.List;
        _order = state.Order;
        Scale.Value = state.Size;
        _building = false;
        return ReloadAsync(offset: state.Offset);
    }

    private async void EnterPage(object sender, RoutedEventArgs e)
    {
        if (_shell != null || Window.GetWindow(this)?.DataContext is not MainWindowViewModel shell) return;
        _shell = shell;
        shell.ProjectChanged += ProjectChanged;
        ResourceManager.Shared.ImagesChanged += QueueRefresh;
        ResourceManager.Shared.Used += OnUsed;
        if (!_started)
        {
            var pref = BrowserPreferences.Current;
            _project = shell.ProjectRoot;
            if (pref.Project == null || pref.Project == _project) Location = pref.Location ?? Home;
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
        _shell.ProjectChanged -= ProjectChanged;
        ResourceManager.Shared.ImagesChanged -= QueueRefresh;
        ResourceManager.Shared.Used -= OnUsed;
        _shell = null;
        _refresh.Stop();
        _generation++;
        NamePanel.Visibility = LinkForm.Visibility = Visibility.Collapsed;
        ClearCards();
    }

    private void ProjectChanged()
    {
        _clipboard = null;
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
        NamePanel.Visibility = LinkForm.Visibility = Visibility.Collapsed;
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
        int request = ++_generation;
        var project = _project;
        Status.Text = message ?? "";
        try
        {
            var store = ResourceManager.Shared.Store;
            var (files, folders, catalog) = await Task.Run(() =>
            {
                var items = store.ListImages().Select(i => new Entry(i.Caption,
                    Global + "/" + System.IO.Path.GetDirectoryName(i.RelativePath)!.Replace('\\','/'), i)).ToList();
                if (project != null)
                    items.AddRange(store.ListImages(project).Select(i => new Entry(i.Caption,
                        i.Folder.Length == 0 ? Project : Project + "/" + i.Folder, i)));
                var paths = store.Folders(null).Select(p => Global + "/" + p).ToList();
                if (project != null) paths.AddRange(store.Folders(project).Select(p => Project + "/" + p));
                return (items, paths.ToArray(), store.Catalog(project));
            });
            if (request != _generation) return;
            _files.Clear();
            _files.AddRange(files);
            _folders = folders;
            _catalog = catalog;
            BuildTree();
            if (!_nodes.ContainsKey(Location)) Location = Home;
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
            if (parent != Home) Add(parent);
            var node = new TreeViewItem { Header = NameOf(path), Tag = path, Padding = new Thickness(4,5,4,5),
                IsExpanded = expanded.Contains(path) || path == Global || path == Project };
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
            (parent == Home ? Tree.Items : _nodes[parent].Items).Add(node);
        }
        Add(Home);
        Add(Quick);
        Add(Recent);
        Add(All);
        if (_project != null) Add(Project);
        Add(Global);
        Add(Global + "/images");
        foreach (var path in _folders) Add(path);
        foreach (var file in _files) Add(file.Path);
        _building = false;
    }

    private void TreeChanged(object sender, RoutedPropertyChangedEventArgs<object> e)
    {
        if (!_building && e.NewValue is TreeViewItem { Tag: string path }) Navigate(path);
    }

    internal void Navigate(string path, bool history = true)
    {
        path = path.Trim().Replace('\\','/').Trim('/');
        if (!_nodes.ContainsKey(path)) { Status.Text = "找不到目录 · " + path; return; }
        if (history && path != Location) _navigation.Visit(Location);
        Location = path;
        _building = true;
        Search.Clear();
        _building = false;
        Status.Text = "";
        NamePanel.Visibility = LinkForm.Visibility = Visibility.Collapsed;
        Display();
        try { BrowserPreferences.Save(BrowserPreferences.Current with { Location = path, Project = InProject ? _project : null }); }
        catch (Exception ex) { Status.Text = "位置未保存 · " + ex.Message; }
    }

    private void Travel(bool forward)
    {
        if (_navigation.Move(Location, forward, _nodes.ContainsKey) is string path) Navigate(path, false);
        else UpdateAddress();
    }

    private void GoBack(object sender, RoutedEventArgs e) => Travel(false);
    private void GoForward(object sender, RoutedEventArgs e) => Travel(true);
    private void GoUp(object sender, RoutedEventArgs e) => Navigate(ParentPath(Location));

    private void UpdateAddress()
    {
        Back.IsEnabled = _navigation.CanGoBack;
        Forward.IsEnabled = _navigation.CanGoForward;
        Up.IsEnabled = Location != Home;
        _building = true;
        if (_nodes.TryGetValue(Location, out var node))
        {
            for (var parent = node.Parent as TreeViewItem; parent != null; parent = parent.Parent as TreeViewItem)
                parent.IsExpanded = true;
            node.IsSelected = true;
            node.BringIntoView();
        }
        _building = false;
        Crumbs.Children.Clear();
        string current = Home;
        foreach (string part in Location == Home ? Array.Empty<string>() : Location.Split('/'))
        {
            AddCrumb(current);
            current = current == Home ? part : current + "/" + part;
        }
        AddCrumb(current);
        Trail.ScrollToRightEnd();
        ShortName.Text = NameOf(Location);
        ShortPath.ToolTip = Trail.ToolTip = Location;
    }

    private void AddCrumb(string path)
    {
        Button Icon(string key, string tip) => new()
        {
            Style = (Style)FindResource("PanelIconAction"), Content = FindResource(key), ToolTip = tip,
            Width = 23, Height = 26
        };
        var button = path == Home && Location != Home ? Icon("Icon.Home", path) :
            new Button { Content = NameOf(path), ToolTip = path, Padding = new Thickness(5,0,5,0),
                Style = (Style)FindResource("PanelAction") };
        button.Click += (_, _) => Navigate(path);
        Crumbs.Children.Add(button);
        if (_nodes.Keys.Any(p => p != Home && ParentPath(p) == path))
        {
            var more = Icon("Icon.Next", "浏览下级目录");
            more.Click += (_, _) => FolderMenu(more, path);
            Crumbs.Children.Add(more);
        }
        if (path == Location)
        {
            var edit = Icon("Icon.Edit", "编辑地址 (Alt+D)");
            edit.Click += (_, _) => EditAddress();
            Crumbs.Children.Add(edit);
        }
    }

    private void FolderMenu(Button button, string? parent)
    {
        var menu = PanelMenu.Create(button);
        foreach (string path in _nodes.Keys.Where(p => parent == null || p != Home && ParentPath(p) == parent))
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
        Cards.Focus();
    }

    private bool _hideTree;
    private void ToggleFolders(object sender, RoutedEventArgs e)
    {
        if (ActualWidth - InspectorWidth.Width.Value < 540) FolderMenu(Folders, null);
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
        Trail.Visibility = layout.Tools;
        ShortName.MaxWidth = Math.Max(24, ActualWidth - 90);
        Forward.Visibility = layout.Forward;
        Refresh.Visibility = layout.Refresh;
        Scale.Visibility = layout.Scale;
        FileActions.Visibility = SortAction.Visibility = ViewAction.Visibility = layout.Tools;
        MoreActions.Visibility = layout.More;
        Grid.SetRow(SearchBar, layout.SeparateSearch ? 1 : 0);
        Grid.SetColumn(SearchBar, layout.SeparateSearch ? 0 : 1);
        Grid.SetColumnSpan(SearchBar, layout.SeparateSearch ? 2 : 1);
        SearchBar.Margin = layout.SeparateSearch ? new Thickness(0, 4, 0, 0) : new Thickness(4, 0, 4, 0);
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
        Add("文件操作", () => ShowCommands(MoreActions, Location, SelectedEntries()));
        Add("排序", () => SortMenu(MoreActions, e));
        Add(_list ? "缩略图视图" : "列表视图", () => SwitchView(sender, e));
        if (Forward.IsEnabled) Add("前进", () => GoForward(sender, e));
        Add("刷新", () => RefreshPage(sender, e));
        menu.IsOpen = true;
    }
}
