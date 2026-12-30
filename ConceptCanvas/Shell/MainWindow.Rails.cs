using ConceptCanvas.CanvasEditor;
using System.Windows;
using System.Windows.Controls.Primitives;
using System.Windows.Input;

namespace ConceptCanvas.Shell;

public partial class MainWindow
{
    private const double DefaultLeft = 250, DefaultRight = 310;
    private double _leftWidth = DefaultLeft, _rightWidth = DefaultRight;
    private bool _rightResource;
    public bool StepwiseBodyUndo { get; set; }
    public bool KeepRelationOnSwitch { get; set; } = true;
    public bool UseDragThreshold { get; set; } = true;
    public bool ClearSelectionOnPan { get; set; } = true;
    public bool ShowDetailsOnDrag { get; set; }
    public bool FollowConcept { get; set; }
    public bool ExpandDetails { get; set; } = true;

    private void ShowProject(bool open)
    {
        FolderPanel.Visibility = open ? Visibility.Visible : Visibility.Collapsed;
        if (open) LeftLibrary.Visibility = Visibility.Collapsed;
        RefreshRails();
    }

    private void ToggleLibrary(object sender, RoutedEventArgs e)
    {
        if (_changingResourceHost) return;
        if (LeftLibrary.Visibility == Visibility.Visible)
        {
            LeftLibrary.Visibility = Visibility.Collapsed;
            RefreshRails();
        }
        else MoveResource(HostPosition.Left);
    }

    private void CloseRight(object sender, RoutedEventArgs e)
    {
        if (RightHost.Visibility == Visibility.Visible)
        {
            RightHost.Content = null;
            _rightResource = false;
            RefreshRails();
        }
        else if (_viewModel.CurrentPage is CanvasPageView canvas) canvas.TogglePanel();
    }

    private void SelectDetails(object sender, RoutedEventArgs e)
    {
        if (_viewModel.CurrentPage is CanvasPageView canvas) RequestDetails(canvas);
    }

    private void SelectLibrary(object sender, RoutedEventArgs e)
    {
        _rightResource = true;
        RefreshRails();
    }

    internal void RequestDetails(CanvasPageView canvas, bool automatic = false, bool toggle = false)
    {
        if (canvas != _viewModel.CurrentPage) return;
        bool showingResource = RightHost.Visibility == Visibility.Visible;
        if (automatic && !(showingResource ? FollowConcept : ExpandDetails)) return;
        canvas.DetailsOpen = !(toggle && canvas.DetailsVisible);
        _rightResource = !canvas.DetailsOpen && RightHost.Content != null;
        RefreshRails();
    }

    private void RefreshRails()
    {
        static Visibility Visible(bool on) => on ? Visibility.Visible : Visibility.Collapsed;
        var canvas = _viewModel.CurrentPage as CanvasPageView;
        bool details = canvas?.DetailsOpen == true;
        bool hasResource = RightHost.Content != null;
        bool resource = hasResource && (_rightResource || !details);
        LeftRail.Visibility = Visible(FolderPanel.Visibility == Visibility.Visible ||
                                      LeftLibrary.Visibility == Visibility.Visible);
        RightRail.Visibility = Visible(details || hasResource);
        DetailsHost.Content = canvas?.Details;
        MountStatus(_viewModel.CurrentPage);
        WorkspaceOverlay.Child = canvas?.RelationPanel;
        DetailsTab.Visibility = Visible(details);
        DetailsTab.Tag = resource ? null : "active";
        LibraryTab.Visibility = Visible(hasResource);
        LibraryTab.Tag = resource ? "active" : null;
        RightHost.Visibility = RightMore.Visibility = Visible(resource);
        DetailsHost.Visibility = Visible(details && !resource);
        if (canvas != null) canvas.Details.Visibility = DetailsHost.Visibility;
        LayoutRails();
    }

    private System.Windows.Controls.Panel? _statusParent;
    private int _statusIndex;

    // Detached editors and docked resource tools keep their own controls.
    private void MountStatus(object? page)
    {
        FrameworkElement? bar = page switch
        {
            CanvasPageView canvas => canvas.PageStatus,
            TextEditor.TextPageView text => text.PageStatus,
            ResourceManagement.ResourcePageView library => library.PageStatus,
            _ => null
        };
        if (bar == StatusBarHost.Child) return;
        if (StatusBarHost.Child is FrameworkElement old && _statusParent != null)
        {
            StatusBarHost.Child = null;
            old.ClearValue(DataContextProperty);
            _statusParent.Children.Insert(_statusIndex, old);
            _statusParent = null;
        }
        StatusBarHost.Visibility = bar == null ? Visibility.Collapsed : Visibility.Visible;
        if (bar?.Parent is not System.Windows.Controls.Panel parent) return;
        _statusParent = parent;
        _statusIndex = parent.Children.IndexOf(bar);
        parent.Children.Remove(bar);
        bar.SetBinding(DataContextProperty, new System.Windows.Data.Binding("DataContext") { Source = page });
        StatusBarHost.Child = bar;
    }

    private void FitRails(object sender, SizeChangedEventArgs e) => LayoutRails();

    // Keep preferred widths separate from the temporary limits of a small window.
    private void LayoutRails()
    {
        bool left = LeftRail.Visibility == Visibility.Visible;
        bool right = RightRail.Visibility == Visibility.Visible;
        double available = WorkspaceBody.ActualWidth - 48 - 240 - (left ? 5 : 0) - (right ? 5 : 0);
        double rightWidth = right ? Math.Clamp(_rightWidth, 196, Math.Max(196, available - (left ? 126 : 0))) : 0;
        LeftRail.Width = left ? Math.Clamp(_leftWidth, 126, Math.Max(126, available - rightWidth)) : 0;
        RightRail.Width = rightWidth;
        bool narrow = LeftRail.Width < 170;
        AddNote.Content = narrow ? "文本" : "＋文本";
        AddChart.Content = narrow ? "画布" : "＋画布";
        AddFolder.Content = narrow ? "目录" : "＋目录";
    }

    private void ResizeRail(object sender, DragDeltaEventArgs e)
    {
        bool left = sender == LeftGrip;
        double room = WorkspaceBody.ActualWidth - 48 - 240 - 5;
        if (left)
        {
            if (RightRail.Width > 0) room -= RightRail.Width + 5;
            _leftWidth = Math.Clamp(LeftRail.ActualWidth + e.HorizontalChange, 126, Math.Max(126, room));
        }
        else
        {
            if (LeftRail.Width > 0) room -= LeftRail.Width + 5;
            _rightWidth = Math.Clamp(RightRail.ActualWidth - e.HorizontalChange, 196, Math.Max(196, room));
        }
        LayoutRails();
    }

    private void ResetRail(object sender, MouseButtonEventArgs e)
    {
        if (sender == LeftGrip) _leftWidth = DefaultLeft;
        else _rightWidth = DefaultRight;
        LayoutRails();
        e.Handled = true;
    }
}
