using ConceptCanvas.Tabs;
using ConceptCanvas.TextEditor;
using ConceptCanvas.Workspace;
using System.Windows;
using Point = System.Windows.Point;

namespace ConceptCanvas.Shell;

public partial class MainWindow
{
    private readonly Dictionary<TabItemModel, TextPageWindow> _textWindows = new();

    private async void DetachText(TabItemModel tab, Point screen)
    {
        try { await DetachTextAsync(tab, screen, true); }
        catch (Exception ex) { ShowOperationError("分离文本页", ex); }
    }

    internal async Task<TextPageWindow?> DetachTextAsync(TabItemModel tab, Point screen, bool follow = false)
    {
        var navigation = _viewModel.Navigation;
        if (navigation.IsChangingPages || tab != _viewModel.TabManager.SelectedItem ||
            tab.Definition != PageDefinition.Text || _viewModel.CurrentPage is not TextPageView page)
            return null;

        var window = new TextPageWindow(this, tab, page, _viewModel.TabManager.IndexOf(tab));
        try
        {
            await navigation.DetachTextAsync(tab, window.FocusPage);
            // Let the main ContentPresenter release the view before reparenting it.
            CurrentPageHost.UpdateLayout();
            window.Host.Content = page;
            _textWindows.Add(tab, window);
            window.OpenAt(screen, follow);
            return window;
        }
        catch
        {
            _textWindows.Remove(tab);
            window.Host.Content = null;
            window.CloseAfterConfirmation();
            await navigation.RestoreTextAsync(tab, window.Index);
            throw;
        }
    }

    internal bool PreviewTextDock(Point? screen)
    {
        bool over = screen.HasValue && IsVisible && WindowState != WindowState.Minimized &&
            new Rect(MainTabStrip.RenderSize).Contains(MainTabStrip.PointFromScreen(screen.Value));
        DockHint.Visibility = over ? Visibility.Visible : Visibility.Collapsed;
        return over;
    }

    internal async Task DockTextAsync(TextPageWindow window)
    {
        if (_viewModel.Navigation.IsChangingPages || !_textWindows.ContainsKey(window.Tab)) return;
        window.Host.Content = null;
        window.UpdateLayout();
        await _viewModel.Navigation.RestoreTextAsync(window.Tab, window.Index);
        _textWindows.Remove(window.Tab);
        window.CloseAfterConfirmation();
        if (WindowState == WindowState.Minimized) WindowState = WindowState.Normal;
        Activate();
        UpdateLayout();
        MainTabStrip.EnsureSelectedTabVisible(window.Tab);
        window.FocusContent();
    }

    internal async void TextWindowClosed(TextPageWindow window)
    {
        if (_textWindows.Remove(window.Tab))
            await _viewModel.Navigation.ReleaseTextAsync(window.Tab);
    }
}
