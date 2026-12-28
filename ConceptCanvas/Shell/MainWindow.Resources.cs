using ConceptCanvas.ResourceManagement;
using ConceptCanvas.Tabs;
using ConceptCanvas.Workspace;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Threading;
using Point = System.Windows.Point;

namespace ConceptCanvas.Shell;

public partial class MainWindow
{
    internal enum HostPosition { Left, Right, Tab, Window }
    private bool _changingResourceHost;
    private Point? _railPress;
    private bool _movingRail;

    private HostPosition Destination(Point screen)
    {
        if (new Rect(MainTabStrip.RenderSize).Contains(MainTabStrip.PointFromScreen(screen)))
            return HostPosition.Tab;
        var point = WorkspaceBody.PointFromScreen(screen);
        if (new Rect(WorkspaceBody.RenderSize).Contains(point))
        {
            if (point.X <= Math.Max(68, LeftRail.ActualWidth + 48)) return HostPosition.Left;
            if (point.X >= WorkspaceBody.ActualWidth - Math.Max(68, RightRail.ActualWidth)) return HostPosition.Right;
        }
        return HostPosition.Window;
    }

    internal bool ShowDockHint(Point? screen)
    {
        DockHint.Visibility = SideHint.Visibility = Visibility.Collapsed;
        if (screen == null || !IsVisible || WindowState == WindowState.Minimized) return false;
        var target = Destination(screen.Value);
        if (target == HostPosition.Tab) DockHint.Visibility = Visibility.Visible;
        else if (target != HostPosition.Window)
        {
            bool left = target == HostPosition.Left;
            SideHint.HorizontalAlignment = left ? HorizontalAlignment.Left : HorizontalAlignment.Right;
            SideHint.Width = Math.Min(WorkspaceBody.ActualWidth * .45, left ? _leftWidth : _rightWidth);
            HintLabel.Text = left ? "停靠到左侧" : "停靠到右侧";
            SideHint.Visibility = Visibility.Visible;
        }
        return target != HostPosition.Window;
    }

    private void PreviewResourceTab(Point? screen)
    {
        ShowDockHint(screen);
        PreviewFloat(screen);
    }

    private void PreviewFloat(Point? screen)
    {
        FloatHint.IsOpen = screen != null && Destination(screen.Value) == HostPosition.Window;
        if (!FloatHint.IsOpen) return;
        var p = PointFromScreen(screen!.Value);
        FloatHint.HorizontalOffset = p.X + 12;
        FloatHint.VerticalOffset = p.Y + 12;
    }

    private void BeginRailDrag(object sender, MouseButtonEventArgs e)
    {
        if (sender == LibraryTab) SelectLibrary(sender, e);
        if (!WorkspaceBody.CaptureMouse()) return;
        _railPress = e.GetPosition(WorkspaceBody);
        WorkspaceBody.MouseMove += RailMove;
        WorkspaceBody.MouseLeftButtonUp += RailRelease;
        WorkspaceBody.LostMouseCapture += RailLost;
        e.Handled = true;
    }

    private void RailMove(object sender, MouseEventArgs e)
    {
        if (_railPress is not Point start) return;
        var point = e.GetPosition(WorkspaceBody);
        if (!_movingRail && (point - start).Length < SystemParameters.MinimumHorizontalDragDistance) return;
        _movingRail = true;
        var screen = WorkspaceBody.PointToScreen(point);
        ShowDockHint(screen);
        PreviewFloat(screen);
    }

    private void RailRelease(object sender, MouseButtonEventArgs e)
    {
        var screen = WorkspaceBody.PointToScreen(e.GetPosition(WorkspaceBody));
        bool move = _movingRail;
        CancelRailDrag();
        if (move) MoveResource(Destination(screen), screen);
    }

    private void RailLost(object sender, MouseEventArgs e) => CancelRailDrag();

    private bool CancelRailDrag()
    {
        if (_railPress == null) return false;
        _railPress = null;
        _movingRail = false;
        WorkspaceBody.MouseMove -= RailMove;
        WorkspaceBody.MouseLeftButtonUp -= RailRelease;
        WorkspaceBody.LostMouseCapture -= RailLost;
        WorkspaceBody.ReleaseMouseCapture();
        ShowDockHint(null);
        FloatHint.IsOpen = false;
        return true;
    }

    private void ResourceMenu(object sender, RoutedEventArgs e)
    {
        var menu = new ContextMenu { PlacementTarget = (Button)sender, Placement = PlacementMode.Bottom,
            Style = (Style)FindResource("TopBarMenuContextMenuStyle") };
        foreach (var (title, target) in new[] { ("停靠到左侧", HostPosition.Left), ("停靠到右侧", HostPosition.Right),
            ("移至标签栏", HostPosition.Tab), ("独立浮窗", HostPosition.Window) })
        {
            var item = new MenuItem { Header = title, Style = (Style)FindResource("TopBarMenuItemStyle") };
            item.Click += (_, _) => MoveResource(target);
            menu.Items.Add(item);
        }
        menu.IsOpen = true;
    }

    private void DockResource(ResourceWindow tool, Point screen)
    {
        if (ResourceTool == tool) MoveResource(Destination(screen));
    }

    private void DetachResource(TabItemModel tab, Point screen)
    {
        if (_viewModel.TabManager.SelectedItem == tab) MoveResource(Destination(screen), screen);
    }

    private async void MoveResource(HostPosition target, Point? screen = null)
    {
        try { await MoveResourceAsync(target, screen); }
        catch (Exception ex) { ShowOperationError("移动资源管理器", ex); }
    }

    internal async Task MoveResourceAsync(HostPosition target, Point? screen = null)
    {
        if (_changingResourceHost) return;
        _changingResourceHost = true;
        Task? restore = null;
        try
        {
            var tabs = _viewModel.TabManager;
            var tab = tabs.Tabs.FirstOrDefault(t => t.Definition == PageDefinition.ResourceManager);
            ResourcePageView? page = null;
            if (tab != null && _viewModel.PageManager.TryGetController(tab.PageId, out var controller))
                page = controller?.View as ResourcePageView;
            var previous = ResourceTool?.Browser ?? page ?? (LeftHost.Content ?? RightHost.Content) as ResourcePageView;
            var state = previous?.Snapshot();
            ResourcePageView next;
            if (target == HostPosition.Tab)
            {
                var opened = await _viewModel.Navigation.OpenPageAsync(PageDefinition.ResourceManager, "资源管理器");
                if (_viewModel.CurrentPage is not ResourcePageView browser) return;
                next = browser;
                MainTabStrip.EnsureSelectedTabVisible(opened);
            }
            else if (target == HostPosition.Window)
            {
                ShowResourceWindow();
                if (ResourceTool is not { } tool) return;
                if (screen.HasValue) tool.PlaceAtPointer(screen.Value);
                next = tool.Browser;
            }
            else
            {
                var host = target == HostPosition.Left ? LeftHost : RightHost;
                next = host.Content as ResourcePageView ?? new ResourcePageView();
                host.Content = next;
            }

            if (target != HostPosition.Window) ResourceTool?.Close();
            if (target != HostPosition.Left)
            {
                LeftLibrary.Visibility = Visibility.Collapsed;
                LeftHost.Content = null;
            }
            else
            {
                FolderPanel.Visibility = Visibility.Collapsed;
                LeftLibrary.Visibility = Visibility.Visible;
            }
            _rightResource = target == HostPosition.Right;
            if (!_rightResource) RightHost.Content = null;
            if (target != HostPosition.Tab && tab != null)
            {
                if (tabs.SelectedItem == tab)
                {
                    var canvas = _viewModel.LastCanvas;
                    if (canvas == null || !tabs.Tabs.Contains(canvas))
                        canvas = tabs.Tabs.FirstOrDefault(t => t.Definition == PageDefinition.Canvas);
                    if (canvas != null) await _viewModel.Navigation.SelectTabAsync(canvas);
                    else if (tabs.Count == 1) await _viewModel.OpenPageAsync(PageDefinition.StartPage, "主页");
                }
                await _viewModel.Navigation.CloseTabAsync(tab);
            }
            RefreshRails();
            await Dispatcher.InvokeAsync(UpdateLayout, DispatcherPriority.Loaded);
            if (tabs.SelectedItem != null) MainTabStrip.EnsureSelectedTabVisible(tabs.SelectedItem);
            if (target != HostPosition.Window && previous != null) Activate();
            if (state != null && next != previous && next.IsLoaded) restore = next.RestoreAsync(state);
        }
        finally { _changingResourceHost = false; }
        if (restore != null) await restore;
    }
}
