using ConceptCanvas.CanvasEditor;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Threading;

namespace ConceptCanvas.Shell;

public partial class HistoryPanel : UserControl
{
    private CanvasPageController? _page;
    private bool _pending;
    internal event RoutedEventHandler? Dismissed;
    public HistoryPanel() => InitializeComponent();
    private void Close(object sender, RoutedEventArgs e) => Dismissed?.Invoke(this, e);

    internal void Attach(CanvasPageController? page)
    {
        if (_page != null) _page.HistoryChanged -= QueueRefresh;
        _page = page;
        if (page != null) page.HistoryChanged += QueueRefresh;
        RefreshRows();
    }

    private void QueueRefresh()
    {
        if (_pending) return;
        _pending = true;
        Dispatcher.InvokeAsync(() => { _pending = false; RefreshRows(); }, DispatcherPriority.Background);
    }

    private void RefreshRows()
    {
        UndoRows.ItemsSource = _page?.HistoryRows(false).ToArray();
        RedoRows.ItemsSource = _page?.HistoryRows(true).ToArray();
        if (_page == null) return;
        UndoMeter.Text = $"{_page.UndoCount} / {_page.HistoryCapacity}";
        RedoMeter.Text = $"{_page.RedoCount} / {_page.HistoryCapacity}";
        EmptyUndo.Visibility = _page.UndoCount == 0 ? Visibility.Visible : Visibility.Collapsed;
        EmptyRedo.Visibility = _page.RedoCount == 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    private void Move(object sender, DragDeltaEventArgs e)
    {
        var offset = (TranslateTransform)RenderTransform;
        offset.X += e.HorizontalChange;
        offset.Y += e.VerticalChange;
        ClampTo((FrameworkElement)Parent);
    }

    internal void ClampTo(FrameworkElement area)
    {
        var offset = (TranslateTransform)RenderTransform;
        MaxWidth = area.ActualWidth;
        MaxHeight = area.ActualHeight;
        offset.X = Math.Clamp(offset.X, Math.Min(0, Width - MaxWidth), 0);
        offset.Y = Math.Clamp(offset.Y, 0, Math.Max(0, MaxHeight - Height));
    }
}
