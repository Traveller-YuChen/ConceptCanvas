using ConceptCanvas.CanvasEditor;
using System.Windows;

namespace ConceptCanvas.Shell;

public partial class MainWindow
{
    internal int HistoryCapacity { get; private set; } = CanvasPageController.DefaultCapacity;

    internal void SetHistoryCapacity(int capacity)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(capacity);
        HistoryCapacity = capacity;
        foreach (var tab in _viewModel.Navigation.OpenPages)
            if (_viewModel.PageManager.TryGetController(tab.PageId, out var item) && item is CanvasPageController page)
                page.ResizeHistory(capacity);
    }

    private void UpdateHistoryPage()
    {
        var page = (_viewModel.CurrentPage as CanvasPageView)?.DataContext as CanvasPageController;
        HistoryButton.IsEnabled = page != null;
        if (page == null) { HideHistory(); return; }
        page.ResizeHistory(HistoryCapacity);
        if (History.Visibility == Visibility.Visible) History.Attach(page);
    }

    private void HideHistory()
    {
        History.Visibility = Visibility.Collapsed;
        History.Attach(null);
    }

    private void ToggleHistory(object? sender, RoutedEventArgs e)
    {
        if (History.IsVisible) { HideHistory(); return; }
        if (_viewModel.CurrentPage is not CanvasPageView { DataContext: CanvasPageController page }) return;
        if (Guide.IsVisible) ToggleGuide(this, e);
        Notices.SetOpen(false);
        History.Visibility = Visibility.Visible;
        History.Attach(page);
        History.ClampTo(GuideArea);
    }
}
