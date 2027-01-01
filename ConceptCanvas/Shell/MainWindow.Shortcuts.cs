using ConceptCanvas.CanvasEditor;
using ConceptCanvas.Dialogs;
using ConceptCanvas.TextEditor;
using ConceptCanvas.Tabs;
using ConceptCanvas.Workspace;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Controls.Primitives;

namespace ConceptCanvas.Shell;

public partial class MainWindow
{
    private IInputElement? _previousFocus;

    private System.Windows.Media.TranslateTransform GuideOffset => (System.Windows.Media.TranslateTransform)Guide.RenderTransform;

    private void GuideAreaChanged(object sender, SizeChangedEventArgs e)
    {
        History.ClampTo(GuideArea);
        Guide.MaxHeight = Math.Max(230, GuideArea.ActualHeight * 0.9);
        ClampGuide(GuideOffset.X, GuideOffset.Y);
    }

    private void MoveGuide(object sender, DragDeltaEventArgs e)
    {
        // Ignore the scrollbar thumb inside the help list.
        if (e.OriginalSource != Guide.DragHandle) return;
        ClampGuide(GuideOffset.X + e.HorizontalChange, GuideOffset.Y + e.VerticalChange);
        e.Handled = true;
    }

    private void ClampGuide(double x, double y)
    {
        GuideOffset.X = Math.Clamp(x, Math.Min(0, Guide.ActualWidth - GuideArea.ActualWidth), 0);
        GuideOffset.Y = Math.Clamp(y, 0, Math.Max(0, GuideArea.ActualHeight - Guide.ActualHeight));
    }

    private void ToggleNotices(object sender, RoutedEventArgs e)
    {
        if (Guide.IsVisible) ToggleGuide(sender, e);
        HideHistory();
        Notices.SetOpen(!Notices.IsOpen);
    }

    private void ToggleGuide(object sender, RoutedEventArgs e)
    {
        if (Guide.IsVisible)
        {
            Guide.Visibility = Visibility.Collapsed;
            if (_previousFocus is UIElement { IsVisible: true } previous) previous.Focus();
            _previousFocus = null;
            return;
        }

        Notices.SetOpen(false);
        HideHistory();
        _previousFocus = Keyboard.FocusedElement;
        Guide.Visibility = Visibility.Visible;
        Guide.StartSearch();
    }

    protected override void OnPreviewMouseDown(MouseButtonEventArgs e)
    {
        if (Guide.IsVisible && !Guide.IsMouseOver && !GuideButton.IsMouseOver)
            ToggleGuide(this, e);
        if (Notices.IsOpen && !Notices.IsMouseOver && !Bell.IsMouseOver) Notices.SetOpen(false);
        base.OnPreviewMouseDown(e);
    }

    protected override void OnPreviewKeyDown(KeyEventArgs e)
    {
        base.OnPreviewKeyDown(e);
        if (e.Handled) return;
        if (History.IsVisible && e.Key == Key.Escape && History.IsKeyboardFocusWithin)
        {
            HideHistory();
            e.Handled = true;
            return;
        }
        if (Notices.IsOpen && e.Key == Key.Escape)
        {
            Notices.SetOpen(false);
            e.Handled = true;
            return;
        }
        if (Notices.IsKeyboardFocusWithin && e.Key is Key.Delete or Key.Back) return;
        var modifiers = Keyboard.Modifiers;
        bool backwards = modifiers == (ModifierKeys.Control | ModifierKeys.Shift);
        if ((e.Key == Key.F1 && modifiers == ModifierKeys.None) ||
            e.Key == Key.Escape && Guide.IsVisible)
        {
            if (!e.IsRepeat) ToggleGuide(this, e);
            e.Handled = true;
            return;
        }

        if (e.Key == Key.Escape && CurrentPageHost.Content is CanvasPageView dragging && dragging.CancelActiveGesture())
        {
            e.Handled = true;
            return;
        }

        // A retained selection does not grant the window permission to delete.
        var key = e.Key == Key.ImeProcessed ? e.ImeProcessedKey : e.Key;
        if (key is Key.Delete or Key.Back && modifiers == ModifierKeys.None &&
            !Guide.IsVisible && !LeftRail.IsKeyboardFocusWithin && !RightRail.IsKeyboardFocusWithin && e.OriginalSource is not TextBoxBase &&
            CurrentPageHost.Content is CanvasPageView canvas && canvas.Viewport.IsKeyboardFocusWithin)
        {
            e.Handled = canvas.TryDeleteSelection();
            return;
        }

        if (modifiers != ModifierKeys.Control && !backwards) return;
        if (Guide.IsVisible && (e.Key == Key.Tab || (!backwards && e.Key is Key.T or Key.W or Key.N or Key.O)))
            ToggleGuide(this, e);

        switch (e.Key)
        {
            case Key.Tab:
                MainTabStrip.SelectByOffset(backwards ? -1 : 1, wrap: true);
                break;
            case Key.T when !backwards:
                if (!e.IsRepeat) ShowCreateTabWindow();
                break;
            case Key.W when !backwards:
                if (!e.IsRepeat && _viewModel.TabManager.SelectedItem is { } current)
                    MainTabStrip.CloseTab(current);
                break;
            case Key.F when backwards:
                if (e.IsRepeat) break;
                if (Guide.IsVisible) ToggleGuide(this, e);
                if (_folder == null) ChooseFolder(focusSearch: true);
                else
                {
                    ShowProject(true);
                    Query.Focus();
                    Query.SelectAll();
                }
                break;
            case Key.O when backwards:
            case Key.B when !backwards:
                if (e.IsRepeat) break;
                if (Guide.IsVisible) ToggleGuide(this, e);
                if (e.Key == Key.O) ChooseFolder();
                else ToggleFolder();
                break;
            case Key.M when backwards:
                if (!e.IsRepeat) ToggleRows();
                break;
            default:
                return;
        }
        e.Handled = true;
    }

    private void ToggleRows() => MainTabStrip.IsMultiLine = !MainTabStrip.IsMultiLine;

    private bool ConfirmTabClose(TabItemModel tab) => ConfirmPageClose(tab, this);

    internal bool ConfirmPageClose(TabItemModel tab, Window owner)
    {
        if (tab.Definition.Type == PageType.canvas &&
            _viewModel.PageManager.TryGetController(tab.PageId, out var controller) &&
            controller?.View is CanvasPageView canvas)
        {
            if (canvas.GestureActive) return false;
            if (canvas.Importing)
            {
                MessageBox.Show(this, "图片正在导入，请完成后再关闭。", "导入图片");
                return false;
            }
            canvas.CommitTitle();
        }
        if (tab.Definition.Type is not (PageType.text or PageType.canvas) ||
            !_viewModel.PageManager.TryGetState(tab.PageId, out var state) ||
            state is not { IsSaved: false, LastModifiedTime: not null }) return true;

        var dialog = new UnsavedChangesWindow(tab.Title, state.Path) { Owner = owner };
        if (tab.Definition.Type == PageType.text)
        {
            // 退出时确认的可能是后台标签，必须按 PageId 保存。
            if (!_viewModel.PageManager.TryGetController(tab.PageId, out var page) ||
                page is not TextPageController text) return false;
            dialog.SaveText = () => DocumentConflictWindow.TrySave(dialog, text);
        }
        return dialog.ShowDialog() == true &&
            (!dialog.SaveRequested || tab.Definition.Type == PageType.text || SaveCanvas(tab));
    }

    protected override void OnClosing(System.ComponentModel.CancelEventArgs e)
    {
        base.OnClosing(e);
        if (e.Cancel) return;
        foreach (var tab in _viewModel.Navigation.OpenPages.ToArray())
        {
            if (ConfirmTabClose(tab)) continue;
            e.Cancel = true;
            return;
        }
        if (SessionReady.IsCompletedSuccessfully && !_viewModel.Navigation.IsChangingPages)
            SaveSession();
    }

    protected override void OnClosed(EventArgs e)
    {
        RetireFolderTree(closing: true);
        HideHistory();
        foreach (var window in _textWindows.Values.ToArray()) window.CloseAfterConfirmation();
        base.OnClosed(e);
    }

    private bool IsTabBackground(MouseButtonEventArgs e)
    {
        for (var node = e.OriginalSource as DependencyObject; node != null; node = GetParent(node))
        {
            if (node is TabItemView) return false;
            if (node == MainTabStrip) return true;
        }
        return false;
    }

    private void TabStripLeftDown(object sender, MouseButtonEventArgs e)
    {
        if (e.ClickCount != 2 || !IsTabBackground(e)) return;
        e.Handled = true;
        AddTabButton_Click(sender, e);
    }

    private void TabStripRightUp(object sender, MouseButtonEventArgs e)
    {
        if (!IsTabBackground(e)) return;
        e.Handled = true;
        var menu = new ContextMenu
        {
            PlacementTarget = MainTabStrip,
            Style = (Style)FindResource("TopBarMenuContextMenuStyle")
        };
        var style = (Style)FindResource("TopBarMenuItemStyle");
        var create = CreateMenuItem("新建标签", "Ctrl+T", style);
        var rows = CreateMenuItem(MainTabStrip.IsMultiLine ? "切换为单行" : "切换为多行", "Ctrl+Shift+M", style);
        create.Click += (_, _) => ShowCreateTabWindow();
        rows.Click += (_, _) => ToggleRows();
        menu.Items.Add(create);
        menu.Items.Add(rows);
        menu.IsOpen = true;
    }
}
