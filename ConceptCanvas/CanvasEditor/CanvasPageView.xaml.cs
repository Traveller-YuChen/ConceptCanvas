using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using Point = System.Windows.Point;
using Brushes = System.Windows.Media.Brushes;

namespace ConceptCanvas.CanvasEditor;

public partial class CanvasPageView : UserControl
{
    private CanvasPageController Page => (CanvasPageController)DataContext;
    private readonly DrawingBrush _dots;
    private Border? _selected;
    private TextBox? _editor;
    private bool _creating;
    private MouseButton? _drag;
    private Point _last;
    private bool _restored;

    public CanvasPageView()
    {
        InitializeComponent();
        Loaded += RestoreCanvas;
        SizeChanged += (_, _) =>
        {
            DetailsColumn.MaxWidth = Math.Clamp(ActualWidth - 240, 200, 540);
            Coordinates.Visibility = ActualWidth < 710 ? Visibility.Collapsed : Visibility.Visible;
        };
        UpdateNodeCount();
        _dots = ((DrawingBrush)Viewport.Background).Clone();
        Viewport.Background = _dots;
        Unloaded += (_, _) =>
        {
            FinishEditing();
            EndDrag();
            CloseRelation();
        };
    }

    private void RestoreCanvas(object sender, RoutedEventArgs e)
    {
        Loaded -= RestoreCanvas;
        _restored = true;
        var (x, y, zoom) = Page.CameraState;
        ApplyCamera(new Matrix(zoom, 0, 0, zoom, Viewport.ActualWidth / 2 - x * zoom,
                               Viewport.ActualHeight / 2 - y * zoom));
        var cards = Page.Nodes.ToDictionary(node => node, AddCard);
        World.UpdateLayout();
        foreach (var edge in Page.Edges)
            Links.Children.Add(new CanvasEdgeView(edge, cards[edge.From], cards[edge.To]));
        RefreshLinks();
        UpdateNodeCount();
    }

    internal bool Locate(Guid id, Guid? target, string? label, string query)
    {
        CommitTitle();
        Point center;
        if (target != null)
        {
            var link = Links.Children.OfType<CanvasEdgeView>().FirstOrDefault(v =>
                v.Edge.From.Id == id && v.Edge.To.Id == target && v.Edge.Label == label);
            if (link == null) return false;
            SelectNode(null);
            SelectEdge(link);
            center = link.LabelCenter;
        }
        else
        {
            var card = World.Children.OfType<Border>().FirstOrDefault(c =>
                c.DataContext is CanvasBlockItem item && item.Id == id);
            if (card?.DataContext is not CanvasBlockItem node) return false;
            int at = node.Body.IndexOf(query, StringComparison.OrdinalIgnoreCase);
            if (at < 0 && !node.Name.Contains(query, StringComparison.OrdinalIgnoreCase)) return false;
            if (!DetailsVisible) TogglePanel();
            if (at >= 0) Details.ShowSource();
            SelectNode(card);
            UpdateLayout();
            center = new Point(node.X + card.ActualWidth / 2, node.Y + card.ActualHeight / 2);
            if (at >= 0)
            {
                var body = Details.BodyEditor;
                at = body.Text.IndexOf(query, StringComparison.OrdinalIgnoreCase);
                if (at < 0) return false;
                body.Focus();
                body.Select(at, query.Length);
                int line = body.GetLineIndexFromCharacterIndex(at);
                if (line >= 0) body.ScrollToLine(line);
            }
        }
        var delta = ViewCenter - Camera.Transform(center);
        Pan(delta.X, delta.Y);
        return true;
    }

    internal void CommitTitle() => FinishEditing();

    private void ViewportChanged(object sender, SizeChangedEventArgs e)
    {
        // Keep the same world point in the center when the window changes size.
        Pan((e.NewSize.Width - e.PreviousSize.Width) / 2,
            (e.NewSize.Height - e.PreviousSize.Height) / 2);
    }

    private void Pan(double x, double y)
    {
        var matrix = Camera.Matrix;
        matrix.Translate(x, y);
        ApplyCamera(matrix);
    }

    private void Zoom(object sender, MouseWheelEventArgs e)
    {
        if (_drag == null) ZoomAt(e.GetPosition(Viewport), e.Delta);
        e.Handled = true;
    }

    private Point ViewCenter => new(Viewport.ActualWidth / 2, Viewport.ActualHeight / 2);

    internal bool DetailsVisible => Details.Visibility == Visibility.Visible;
    internal void ZoomStep(int direction) => ZoomAt(ViewCenter, direction * 120);
    internal void ActualSize() => SetScale(ViewCenter, 1);

    internal void FitNodes()
    {
        var bounds = Rect.Empty;
        foreach (Border card in World.Children)
            bounds.Union(new Rect(Canvas.GetLeft(card), Canvas.GetTop(card), card.ActualWidth, card.ActualHeight));
        if (bounds.IsEmpty || bounds.Width < 1 || bounds.Height < 1) return;

        double scale = Math.Min((Viewport.ActualWidth - 64) / bounds.Width,
                                (Viewport.ActualHeight - 64) / bounds.Height);
        scale = Math.Clamp(scale, 0.25, 1);
        ApplyCamera(new Matrix(scale, 0, 0, scale,
            ViewCenter.X - bounds.X * scale - bounds.Width * scale / 2,
            ViewCenter.Y - bounds.Y * scale - bounds.Height * scale / 2));
    }

    private void ZoomInClick(object sender, RoutedEventArgs e) => ZoomStep(1);
    private void ZoomOutClick(object sender, RoutedEventArgs e) => ZoomStep(-1);
    private void ResetZoom(object sender, RoutedEventArgs e) => ActualSize();

    private void ZoomAt(Point pointer, int delta)
        => SetScale(pointer, Math.Clamp(Camera.Matrix.M11 * Math.Pow(1.12, delta / 120.0), 0.25, 4));

    private void SetScale(Point pointer, double scale)
    {
        var matrix = Camera.Matrix;
        double factor = scale / matrix.M11;
        matrix.ScaleAt(factor, factor, pointer.X, pointer.Y);
        ApplyCamera(matrix);
    }

    private void ApplyCamera(Matrix matrix)
    {
        Camera.Matrix = matrix;
        // Keep the dot grid legible without drawing an unbounded background.
        double step = 24 * matrix.M11;
        while (step < 16) step *= 2;
        while (step > 32) step /= 2;
        _dots.Viewport = new Rect(matrix.OffsetX % step - step / 2,
            matrix.OffsetY % step - step / 2, step, step);
        var center = new Point(Viewport.ActualWidth / 2, Viewport.ActualHeight / 2);
        var world = Camera.Inverse!.Transform(center);
        if (_restored && IsLoaded && DataContext is CanvasPageController page)
            page.CameraState = (world.X, world.Y, matrix.M11);
        Coordinates.Text = $"X  {world.X:0}     Y  {world.Y:0}";
        ZoomOut.IsEnabled = matrix.M11 > 0.250001;
        ZoomIn.IsEnabled = matrix.M11 < 3.999999;
        ScaleLabel.Text = $"{matrix.M11 * 100:0}%";
    }

    private void PointerDown(object sender, MouseButtonEventArgs e)
    {
        if (_drag != null) return;
        var position = e.GetPosition(Viewport);
        if (e.ChangedButton == MouseButton.Middle)
        {
            Viewport.Focus();
            StartDrag(MouseButton.Middle, position);
        }
        else if (e.ChangedButton == MouseButton.Left)
        {
            if (_editor?.IsMouseOver == true) return;
            var hit = e.OriginalSource as FrameworkElement;
            var node = hit as Border;
            if (node?.Parent != World) node = null;
            Viewport.Focus();
            FinishEditing();
            SelectNode(node);
            if (hit?.Parent is CanvasEdgeView edge)
            {
                SelectEdge(edge);
                if (e.ClickCount == 2) OpenRelation(edge.From, edge.To);
            }
            else if (node != null && Keyboard.Modifiers.HasFlag(ModifierKeys.Shift))
                BeginLink(node, position);
            else if (e.ClickCount == 2)
            {
                if (node == null) CreateNode(Camera.Inverse!.Transform(position));
                else EditTitle(node);
            }
            else if (node != null) StartDrag(MouseButton.Left, position);
            else BeginBox(position);
        }
        else return;
        e.Handled = true;
    }

    private void StartDrag(MouseButton button, Point position)
    {
        if (!Viewport.CaptureMouse()) return;
        _drag = button;
        _last = position;
        if (button == MouseButton.Middle) Viewport.Cursor = Cursors.Hand;
    }

    private void PointerMove(object sender, MouseEventArgs e)
    {
        if (_drag == null) return;
        DragTo(e.GetPosition(Viewport));
    }

    private void DragTo(Point position)
    {
        var delta = position - _last;
        _last = position;
        if (_boxOrigin != null) ResizeBox(position);
        else if (PreviewLine.Visibility == Visibility.Visible) PreviewLink(position);
        else if (_drag == MouseButton.Middle) Pan(delta.X, delta.Y);
        else if (_selected?.DataContext is CanvasBlockItem node)
        {
            node.X += delta.X / Camera.Matrix.M11;
            node.Y += delta.Y / Camera.Matrix.M11;
            Place(_selected, node);
            RefreshLinks(_selected);
            Page.MarkChanged();
        }
    }

    private void PointerUp(object sender, MouseButtonEventArgs e)
    {
        if (e.ChangedButton != _drag) return;
        CompleteDrag(e.GetPosition(Viewport));
    }

    private void CompleteDrag(Point position)
    {
        if (_boxOrigin != null)
        {
            ResizeBox(position);
            _boxOrigin = null; // Keep the selection on normal release, clear it on capture loss.
        }
        if (PreviewLine.Visibility == Visibility.Visible) DropLink(position);
        else EndDrag();
    }

    private void CaptureLost(object sender, MouseEventArgs e)
    {
        if (e.OriginalSource == Viewport) EndDrag();
    }

    private void EndDrag()
    {
        if (_boxOrigin != null)
        {
            ClearBox();
            UpdateNodeCount();
        }
        _boxOrigin = null;
        SelectionBox.Visibility = Visibility.Collapsed;
        PreviewLine.Visibility = Visibility.Collapsed;
        _drag = null;
        Viewport.Cursor = null;
        if (Viewport.IsMouseCaptured) Viewport.ReleaseMouseCapture();
    }

    private static void Place(Border card, CanvasBlockItem node)
    {
        Canvas.SetLeft(card, node.X);
        Canvas.SetTop(card, node.Y);
    }

    private void CreateNode(Point center)
    {
        var node = Page.Add(center.X - 70, center.Y - 24);
        var card = AddCard(node);
        SelectNode(card);
        EditTitle(card, true);
    }

    private Border AddCard(CanvasBlockItem node)
    {
        var card = new Border
        {
            DataContext = node, MinWidth = 140, MaxWidth = 320, MinHeight = 48,
            Padding = new Thickness(14, 8, 14, 8), CornerRadius = new CornerRadius(9),
            BorderThickness = new Thickness(2)
        };
        card.SetResourceReference(Border.BackgroundProperty, "Brush.TopBarBackground");
        Place(card, node);
        card.SizeChanged += (_, _) => RefreshLinks(card);
        card.Child = NodeTitle(node);
        World.Children.Add(card);
        return card;
    }

    private void SelectNode(Border? card)
    {
        ClearBox();
        SelectEdge(null);
        if (_selected != null)
        {
            _selected.SetResourceReference(Border.BorderBrushProperty, "Brush.TabToggleBorder");
            Panel.SetZIndex(_selected, 0);
        }
        _selected = card;
        Details.ShowNode(card?.DataContext as CanvasBlockItem);
        UpdateNodeCount();
        if (card == null) return;
        card.SetResourceReference(Border.BorderBrushProperty, "Brush.TabHighlight");
        Panel.SetZIndex(card, 1);
    }

    private void EditTitle(Border card, bool creating = false)
    {
        _creating = creating;
        _editor = new TextBox
        {
            Text = ((CanvasBlockItem)card.DataContext).Name, FontSize = 15,
            FontWeight = FontWeights.SemiBold, TextAlignment = TextAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center, Background = Brushes.Transparent,
            BorderThickness = new Thickness(0), TextWrapping = TextWrapping.Wrap
        };
        _editor.SetResourceReference(ForegroundProperty, "Brush.TextPrimary");
        card.Child = _editor;
        UpdateNodeCount();
        _editor.LostKeyboardFocus += EditorLostFocus;
        _editor.Focus();
        _editor.SelectAll();
    }

    private void EditorLostFocus(object sender, KeyboardFocusChangedEventArgs e) => FinishEditing();

    private void FinishEditing(bool cancel = false)
    {
        if (_editor == null || _selected == null) return;
        string title = _editor.Text.Trim();
        _editor.LostKeyboardFocus -= EditorLostFocus;
        _editor = null;
        UpdateNodeCount();
        if (cancel && _creating)
        {
            TryDeleteSelection();
            return;
        }
        var node = (CanvasBlockItem)_selected.DataContext;
        if (!cancel && title.Length > 0 && title != node.Name)
        {
            node.Name = title;
            Details.ShowNode(node);
            Page.MarkChanged();
        }
        _selected.Child = NodeTitle(node);
    }

    private static TextBlock NodeTitle(CanvasBlockItem node) => new()
    {
        Text = node.Name, FontSize = 15, FontWeight = FontWeights.SemiBold,
        TextAlignment = TextAlignment.Center, VerticalAlignment = VerticalAlignment.Center,
        TextWrapping = TextWrapping.Wrap, IsHitTestVisible = false
    };

    private GridLength _detailsWidth;

    private void ToggleDetails(object sender, RoutedEventArgs e) => TogglePanel();

    internal void TogglePanel()
    {
        bool opening = Details.Visibility == Visibility.Collapsed;
        if (!opening) _detailsWidth = DetailsColumn.Width;
        DetailsColumn.MinWidth = opening ? 200 : 0;
        DetailsColumn.Width = opening ? _detailsWidth : new GridLength(0);
        Details.Visibility = DetailsGrip.Visibility = opening ? Visibility.Visible : Visibility.Collapsed;
        PanelToggle.Content = opening ? "收起正文" : "展开正文";
        Viewport.Focus();
    }

    private void NodeBodyChanged(object? sender, EventArgs e) => Page.MarkChanged();

    private void ReturnToCanvas(object? sender, EventArgs e) => Viewport.Focus();

    private void HandleKey(object sender, KeyEventArgs e)
    {
        if (_editor != null)
        {
            if (e.Key is not (Key.Enter or Key.Escape)) return;
            FinishEditing(e.Key == Key.Escape);
            Viewport.Focus();
        }
        else if (e.Key == Key.E && Keyboard.Modifiers == ModifierKeys.Control && _selected != null)
        {
            if (!e.IsRepeat)
            {
                if (!DetailsVisible) TogglePanel();
                Details.ToggleReading();
            }
        }
        else if (e.Key == Key.Escape)
        {
            if (_drag == null && DetailsVisible && Details.Reading) Details.ToggleReading();
            else
            {
                EndDrag();
                SelectNode(null);
            }
        }
        else return;
        e.Handled = true;
    }
}
