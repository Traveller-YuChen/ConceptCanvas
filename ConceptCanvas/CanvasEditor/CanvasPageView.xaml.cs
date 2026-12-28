using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using Point = System.Windows.Point;

namespace ConceptCanvas.CanvasEditor;

public partial class CanvasPageView : UserControl
{
    private CanvasPageController Page => (CanvasPageController)DataContext;
    private readonly DrawingBrush _dots;
    private CanvasElementView? _selected;
    private TextBox? _editor;
    private bool _creating;
    private MouseButton? _drag;
    private bool _panning;
    private bool _panMoved;
    private Point _last;
    private bool _restored;
    private const double TableInteractionScale = 0.5;
    private bool MoveOnly(CanvasElementView card) =>
        card.Element is CanvasTable && Camera.Matrix.M11 < TableInteractionScale;

    public CanvasPageView()
    {
        InitializeComponent();
        Details.BodyChanged += NodeBodyChanged;
        Details.ReturnToCanvas += ReturnToCanvas;
        Loaded += RestoreCanvas;
        InitializeImages();
        SizeChanged += (_, _) =>
        {
            Coordinates.Visibility = ActualWidth < 710 ? Visibility.Collapsed : Visibility.Visible;
            CountLabel.Visibility = StatusDivider.Visibility = ActualWidth < 450 ? Visibility.Collapsed : Visibility.Visible;
            CanvasTips.Visibility = ActualWidth < 560 ? Visibility.Collapsed : Visibility.Visible;
        };
        UpdateElementCount();
        _dots = ((DrawingBrush)Viewport.Background).Clone();
        Viewport.Background = _dots;
        Unloaded += (_, _) =>
        {
            CancelPlacement();
            FinishEditing();
            EndDrag();
            CloseRelation();
        };
    }

    private void RestoreCanvas(object sender, RoutedEventArgs e)
    {
        Loaded -= RestoreCanvas;
        _restored = true;
        if (Page.IndexWarning != null)
        {
            ImageNotice.Visibility = Visibility.Visible;
            ImageStatus.Text = Page.IndexWarning;
            ImageStatus.ToolTip = Page.IndexWarning;
        }
        var (x, y, zoom) = Page.CameraState;
        ApplyCamera(new Matrix(zoom, 0, 0, zoom, Viewport.ActualWidth / 2 - x * zoom,
                               Viewport.ActualHeight / 2 - y * zoom));
        var cards = Page.Elements.ToDictionary(element => element, AddCard);
        World.UpdateLayout();
        foreach (var edge in Page.Edges)
            Links.Children.Add(new CanvasEdgeView(edge, cards[edge.From], cards[edge.To]));
        RefreshLinks();
        UpdateElementCount();
    }

    internal bool Locate(Guid id, Guid? target, string? label, string query,
        ElementType fromType = ElementType.Concept, ElementType toType = ElementType.Concept)
    {
        CommitTitle();
        Point center;
        if (target != null)
        {
            var link = Links.Children.OfType<CanvasEdgeView>().FirstOrDefault(v =>
                v.Edge.From.Key == new ElementKey(fromType, id) &&
                v.Edge.To.Key == new ElementKey(toType, target.Value) && v.Edge.Label == label);
            if (link == null) return false;
            SelectElement(null);
            SelectEdge(link);
            center = link.LabelCenter;
        }
        else
        {
            var card = World.Children.OfType<ConceptNodeView>().FirstOrDefault(c =>
                c.Node.Id == id);
            if (card == null) return false;
            var node = card.Node;
            int at = node.Body.IndexOf(query, StringComparison.OrdinalIgnoreCase);
            if (at < 0 && !node.Name.Contains(query, StringComparison.OrdinalIgnoreCase)) return false;
            if (at >= 0) Details.ShowSource();
            SelectElement(card);
            if (at >= 0) Host?.RequestDetails(this);
            UpdateLayout();
            center = card.Center;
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
        if (Keyboard.Modifiers.HasFlag(ModifierKeys.Control))
            HandleImageWheel(e.OriginalSource as DependencyObject, e.Delta);
        else if (_drag == null) ZoomAt(e.GetPosition(Viewport), e.Delta);
        e.Handled = true;
    }

    private Point ViewCenter => new(Viewport.ActualWidth / 2, Viewport.ActualHeight / 2);

    internal NodeDetails Details { get; } = new();
    internal bool DetailsOpen { get; set; } = true;
    internal bool DetailsVisible => DetailsOpen && Details.Visibility == Visibility.Visible;
    private Shell.MainWindow? Host => Window.GetWindow(this) as Shell.MainWindow;
    internal void ZoomStep(int direction) => ZoomAt(ViewCenter, direction * 120);
    internal void ActualSize() => SetScale(ViewCenter, 1);

    internal void FitElements()
    {
        var bounds = Rect.Empty;
        foreach (CanvasElementView card in World.Children) bounds.Union(card.Bounds);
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
        // Preserve the exact requested scale at the 50% table editing boundary.
        matrix.M11 = matrix.M22 = scale;
        ApplyCamera(matrix);
    }

    private void ApplyCamera(Matrix matrix)
    {
        double previousScale = Camera.Matrix.M11;
        Camera.Matrix = matrix;
        if (matrix.M11 < TableInteractionScale && previousScale >= TableInteractionScale &&
            PreviewLine.Visibility == Visibility.Visible) EndDrag();
        if (matrix.M11 < TableInteractionScale && previousScale >= TableInteractionScale && Table != null)
        {
            Table.Exit();
            EndDrag();
            Viewport.Focus();
        }
        UpdateTableTools();
        if (matrix.M11 < TableInteractionScale && _drag == null) Viewport.Cursor = null;
        RefreshImages();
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
        if ((previousScale < TableInteractionScale) != (matrix.M11 < TableInteractionScale))
            UpdateElementCount();
        ScaleLabel.Text = $"{matrix.M11 * 100:0}%";
    }

    private void PointerDown(object sender, MouseButtonEventArgs e)
    {
        if (_drag != null) return;
        var position = e.GetPosition(Viewport);
        if (e.ChangedButton == MouseButton.Left && _editor?.IsMouseOver == true) return;
        if (ToolChoices.IsVisible && e.ChangedButton == MouseButton.Right)
        {
            CancelPlacement();
            e.Handled = true;
            return;
        }
        if (Table?.Editor?.IsMouseOver == true && e.ChangedButton != MouseButton.Middle) return;
        if (e.ChangedButton == MouseButton.Right &&
            HitElement(e.OriginalSource as DependencyObject) is TableElementView context)
            TableMenu(context, e.GetPosition(context.Cells));
        else if (e.ChangedButton == MouseButton.Middle)
        {
            Viewport.Focus();
            BeginPan(MouseButton.Middle, position);
        }
        else if (e.ChangedButton == MouseButton.Left)
        {
            var hit = e.OriginalSource as FrameworkElement;
            var node = HitElement(hit);
            Viewport.Focus();
            FinishEditing();
            if (node is TableElementView table)
            {
                TablePointer(table, e, position);
                e.Handled = true;
                return;
            }
            if (node == null && hit?.Parent is not CanvasEdgeView)
            {
                if (IsPlacing) PlaceTool(position);
                else if (Keyboard.Modifiers.HasFlag(ModifierKeys.Shift))
                {
                    SelectElement(null);
                    BeginBox(position);
                }
                else BeginPan(MouseButton.Left, position);
                e.Handled = true;
                return;
            }
            SelectElement(node);
            if (node is ImageElementView image && hit == image.Grip)
                BeginResize(image, position);
            else if (hit?.Parent is CanvasEdgeView edge)
            {
                SelectEdge(edge);
                if (e.ClickCount == 2) OpenRelation(edge.From, edge.To);
            }
            else if (node != null && !MoveOnly(node) && Keyboard.Modifiers.HasFlag(ModifierKeys.Shift))
                BeginLink(node, position);
            else if (e.ClickCount == 2 && node is ConceptNodeView concept) EditTitle(concept);
            else if (node != null) StartDrag(MouseButton.Left, position);
        }
        else return;
        e.Handled = true;
    }

    private void BeginPan(MouseButton button, Point position)
    {
        StartDrag(button, position);
        if (_drag == null) return;
        _panning = true;
        _panMoved = false;
        Viewport.Cursor = Cursors.Hand;
    }

    private void StartDrag(MouseButton button, Point position)
    {
        if (!Viewport.CaptureMouse()) return;
        _drag = button;
        _last = position;
    }

    private void PointerMove(object sender, MouseEventArgs e)
    {
        if (_drag == null)
        {
            if (IsPlacing) { Viewport.Cursor = Cursors.Cross; return; }
            Viewport.Cursor = null;
            if (Table is { } table && !MoveOnly(table) && table.IsMouseOver && table.Editor?.IsMouseOver != true)
            {
                var p = e.GetPosition(table.Cells);
                if (table.Corner(p, Camera.Matrix.M11) is { } corner)
                    Viewport.Cursor = corner.left == corner.top ? Cursors.SizeNWSE : Cursors.SizeNESW;
                else if (table.Divider(p, Camera.Matrix.M11) is { } divider)
                    Viewport.Cursor = divider.column ? Cursors.SizeWE : Cursors.SizeNS;
                else if (table.CellAt(p) is (< 0, _) or (_, < 0)) Viewport.Cursor = Cursors.SizeAll;
            }
            return;
        }
        DragTo(e.GetPosition(Viewport));
    }

    private void DragTo(Point position)
    {
        var delta = position - _last;
        _last = position;
        if (_corner != null && Table is { } cornerTable) ResizeCorner(cornerTable, position);
        else if (_divider != null && Table is { } table) ResizeAxis(table, position);
        else if (_resizing && _selected is ImageElementView image) ResizeTo(image, position);
        else if (_boxOrigin != null) ResizeBox(position);
        else if (PreviewLine.Visibility == Visibility.Visible) PreviewLink(position);
        else if (_panning || _drag == MouseButton.Middle)
        {
            _panMoved |= delta.LengthSquared > 0;
            Pan(delta.X, delta.Y);
        }
        else if (_selected != null && delta.LengthSquared > 0)
        {
            var node = _selected.Element;
            node.X += delta.X / Camera.Matrix.M11;
            node.Y += delta.Y / Camera.Matrix.M11;
            _selected.Place();
            if (Table != null) UpdateTableTools();
            if (_selected is ImageElementView) RefreshImages();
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
        if (_panning && !_panMoved && _drag == MouseButton.Left) SelectElement(null);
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
            Details.ShowElement(null);
            UpdateElementCount();
        }
        _boxOrigin = null;
        SelectionBox.Visibility = Visibility.Collapsed;
        PreviewLine.Visibility = Visibility.Collapsed;
        _corner = null;
        _divider = null;
        _resizing = _panning = false;
        _drag = null;
        Viewport.Cursor = null;
        if (Viewport.IsMouseCaptured) Viewport.ReleaseMouseCapture();
    }

    private CanvasElementView? HitElement(DependencyObject? hit)
    {
        while (hit is Visual && hit != Viewport)
        {
            if (hit is CanvasElementView card && card.Parent == World) return card;
            hit = VisualTreeHelper.GetParent(hit);
        }
        return null;
    }

    private void CreateNode(Point center)
    {
        var node = Page.Add(center.X - 70, center.Y - 24);
        var card = (ConceptNodeView)AddCard(node);
        SelectElement(card);
        EditTitle(card, true);
    }

    private CanvasElementView AddCard(CanvasElement element)
    {
        var card = CanvasElementView.Create(element);
        if (card is TableElementView table) table.Changed += () => Page.MarkChanged();
        card.SizeChanged += (_, _) =>
        {
            RefreshLinks(card);
            if (card == Table) UpdateTableTools();
        };
        World.Children.Add(card);
        return card;
    }

    private void SelectElement(CanvasElementView? card)
    {
        ClearBox();
        SelectEdge(null);
        if (_selected != null)
        {
            if (_selected is ImageElementView old) old.Grip.Visibility = Visibility.Collapsed;
            Table?.Exit();
            _selected.Highlight(false);
            Panel.SetZIndex(_selected, 0);
        }
        _selected = card;
        Details.ShowElement(card?.Element);
        if (card is ConceptNodeView && !DetailsVisible) Host?.RequestDetails(this, automatic: true);
        UpdateElementCount();
        if (card == null) return;
        if (card is ImageElementView image) image.Grip.Visibility = Visibility.Visible;
        card.Highlight(true);
        Panel.SetZIndex(card, 1);
    }

    private void EditTitle(ConceptNodeView card, bool creating = false)
    {
        _creating = creating;
        _editor = card.CreateEditor();
        UpdateElementCount();
        _editor.LostKeyboardFocus += EditorLostFocus;
        _editor.Focus();
        _editor.SelectAll();
    }

    private void EditorLostFocus(object sender, KeyboardFocusChangedEventArgs e) => FinishEditing();

    private void FinishEditing(bool cancel = false)
    {
        if (_editor == null || _selected is not ConceptNodeView concept) return;
        string title = _editor.Text.Trim();
        _editor.LostKeyboardFocus -= EditorLostFocus;
        _editor = null;
        UpdateElementCount();
        if (cancel && _creating)
        {
            TryDeleteSelection();
            return;
        }
        var node = concept.Node;
        if (!cancel && title.Length > 0 && title != node.Name)
        {
            node.Name = title;
            Details.ShowElement(node);
            Page.MarkChanged();
        }
        concept.ShowTitle();
    }

    internal void TogglePanel()
    {
        Host?.RequestDetails(this, toggle: true);
        Viewport.Focus();
    }

    private void NodeBodyChanged(object? sender, EventArgs e) => Page.MarkChanged();

    private void ReturnToCanvas(object? sender, EventArgs e) => Viewport.Focus();

    private void HandleKey(object sender, KeyEventArgs e)
    {
        if (ToolChoices.IsVisible && e.Key == Key.Escape)
        {
            CancelPlacement();
            e.Handled = true;
            return;
        }
        if (TableKey(e)) { e.Handled = true; return; }
        if (_editor != null)
        {
            if (e.Key is not (Key.Enter or Key.Escape)) return;
            FinishEditing(e.Key == Key.Escape);
            Viewport.Focus();
        }
        else if (e.Key == Key.E && Keyboard.Modifiers == ModifierKeys.Control && Details.CurrentConcept != null)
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
                SelectElement(null);
            }
        }
        else return;
        e.Handled = true;
    }
}
