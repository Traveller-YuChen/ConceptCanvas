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
    private ConceptNodeView? _pendingConceptClick;
    private Point _last;
    private bool _restored;
    private const double TableInteractionScale = 0.5;
    private bool MoveOnly(CanvasElementView card) =>
        card.Element is CanvasTable && Camera.Matrix.M11 < TableInteractionScale;

    public CanvasPageView()
    {
        InitializeComponent();
        Details.BodyChanged += (node, delta, separate) => Page.RecordBody(node, delta, separate);
        Details.EndTyping += () => { if (DataContext is CanvasPageController page) page.BreakTyping(); };
        Details.CanStepBody = (node, redo) => DataContext is CanvasPageController page && page.CanEditBody(node, redo);
        Details.StepBody = (node, redo) => NavigateHistory(redo, node);
        InitializeInteraction();
        Details.ReturnToCanvas += ReturnToCanvas;
        Loaded += RestoreCanvas;
        InitializeImages();
        ((Grid)Content).Children.Remove(RelationPanel);
        Loaded += (_, _) =>
        {
            AlignViewport(this, EventArgs.Empty);
            LayoutUpdated += AlignViewport;
        };
        Unloaded += (_, _) => LayoutUpdated -= AlignViewport;
        UpdateElementCount();
        _dots = ((DrawingBrush)Viewport.Background).Clone();
        Viewport.Background = _dots;
        Unloaded += (_, _) =>
        {
            CancelPlacement();
            FinishEditing();
            Table?.CommitCell();
            EndDrag();
            if (_owner?.KeepRelationOnSwitch == false) CloseRelation();
        };
    }

    private void RestoreCanvas(object sender, RoutedEventArgs e)
    {
        Loaded -= RestoreCanvas;
        _restored = true;
        _reference = ViewCenter;
        RememberFrame();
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
        _reference = ViewCenter;
        var delta = ViewCenter - Camera.Transform(center);
        Pan(delta.X, delta.Y);
        return true;
    }

    internal void CommitTitle()
    {
        if (_drag != null) EndDrag();
        Table?.CommitCell();
        FinishEditing();
    }

    // Keep the same point under the user's eyes when a side rail moves.
    // Only a resize of the workspace itself shifts the reference by half its delta.
    private Point _reference;
    private double _left, _workspaceWidth, _height, _width;

    private void RememberFrame()
    {
        var body = Host?.WorkspaceBody;
        _left = body == null ? 0 : Viewport.TranslatePoint(new Point(), body).X;
        _workspaceWidth = body?.ActualWidth ?? Viewport.ActualWidth;
        _width = Viewport.ActualWidth;
        _height = Viewport.ActualHeight;
    }

    private void AlignViewport(object? sender, EventArgs e)
    {
        if (!_restored || !IsVisible || Viewport.ActualWidth <= 0 || Viewport.ActualHeight <= 0) return;
        double left = _left, workspace = _workspaceWidth, height = _height, width = _width;
        RememberFrame();
        double dx = left - _left + (_workspaceWidth - workspace) / 2;
        double dy = (_height - height) / 2;
        if (dx == 0 && dy == 0)
        {
            if (_width != width) RefreshImages();
            return;
        }
        _reference.Offset(dx, dy);
        Pan(dx, dy);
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

        _reference = ViewCenter;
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
        var world = Camera.Inverse!.Transform(_reference);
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
        if (e.ChangedButton == MouseButton.Right)
        {
            if (IsPlacing)
            {
                CancelPlacement();
                e.Handled = true;
                return;
            }
            if (ToolChoices.IsVisible) ShowChoices(false);
        }
        if (Table?.Editor?.IsMouseOver == true && e.ChangedButton != MouseButton.Middle) return;
        if (e.ChangedButton == MouseButton.Right &&
            HitElement(e.OriginalSource as DependencyObject) is TableElementView context)
            TableMenu(context, e.GetPosition(context.Cells));
        else if (e.ChangedButton == MouseButton.Middle)
        {
            if (!Details.IsKeyboardFocusWithin) Viewport.Focus();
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
            bool linking = node != null && !MoveOnly(node) && Keyboard.Modifiers.HasFlag(ModifierKeys.Shift);
            bool defer = node is ConceptNodeView && (linking || e.ClickCount != 2 && Host?.ShowDetailsOnDrag != true);
            SelectElement(node, showDetails: !defer);
            if (node is ImageElementView image && hit == image.Grip)
                BeginResize(image, position);
            else if (hit?.Parent is CanvasEdgeView edge)
            {
                SelectEdge(edge);
                if (e.ClickCount == 2) OpenRelation(edge.From, edge.To);
            }
            else if (node != null && linking)
                BeginLink(node, position);
            else if (e.ClickCount == 2 && node is ImageElementView photo) _ = PreviewImageAsync(photo);
            else if (e.ClickCount == 2 && node is ConceptNodeView concept) EditTitle(concept);
            else if (node != null)
            {
                StartDrag(MouseButton.Left, position);
                if (defer && _drag == MouseButton.Left) _pendingConceptClick = node as ConceptNodeView;
            }
        }
        else return;
        e.Handled = true;
    }

    private void BeginPan(MouseButton button, Point position)
    {
        if (button == MouseButton.Left && Host?.ClearSelectionOnPan != false) SelectElement(null);
        _panStart = Camera.Matrix;
        StartDrag(button, position);
        if (_drag == null) return;
        _panning = true;
        _panMoved = false;
        Viewport.Cursor = Cursors.Hand;
    }

    private void StartDrag(MouseButton button, Point position)
    {
        if (!Viewport.CaptureMouse()) return;
        HistoryEdges.Children.Clear();
        _drag = button;
        CommandManager.InvalidateRequerySuggested();
        _last = position;
        if (button == MouseButton.Left && _selected != null)
            _gesture = (_selected, Geometry.Read(_selected.Element));
        _awaitingThreshold = _gesture != null && Host?.UseDragThreshold != false;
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
        if (_awaitingThreshold && !_panning && PreviewLine.Visibility != Visibility.Visible)
        {
            if (Math.Abs(delta.X) < SystemParameters.MinimumHorizontalDragDistance &&
                Math.Abs(delta.Y) < SystemParameters.MinimumVerticalDragDistance) return;
            _awaitingThreshold = false;
        }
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
            _pendingConceptClick = null;
            var node = _selected.Element;
            node.X += delta.X / Camera.Matrix.M11;
            node.Y += delta.Y / Camera.Matrix.M11;
            _selected.Place();
            if (Table != null) UpdateTableTools();
            if (_selected is ImageElementView) RefreshImages();
            RefreshLinks(_selected);
        }
    }

    private void PointerUp(object sender, MouseButtonEventArgs e)
    {
        if (e.ChangedButton != _drag) return;
        CompleteDrag(e.GetPosition(Viewport));
    }

    private void CompleteDrag(Point position)
    {
        if (!_panning && _gesture?.Card is ConceptNodeView && PreviewLine.Visibility != Visibility.Visible &&
            position != _last) DragTo(position);
        var clicked = _pendingConceptClick;
        if (_panning && _drag == MouseButton.Left)
        {
            // A fast drag can end before WPF delivers another MouseMove.
            if (position != _last) DragTo(position);
            if (!_panMoved)
            {
                Page.EndBodySession();
                SelectElement(null);
            }
        }
        if (_boxOrigin != null)
        {
            ResizeBox(position);
            if (_boxedElements.Count + _boxedLinks.Count > 0) Page.EndBodySession();
            _boxOrigin = null; // Keep the selection on normal release, clear it on capture loss.
        }
        if (PreviewLine.Visibility == Visibility.Visible) DropLink(position);
        else EndDrag();
        if (clicked != null && clicked == _selected) ShowDetails(clicked);
    }

    private void CaptureLost(object sender, MouseEventArgs e)
    {
        if (e.OriginalSource == Viewport) EndDrag();
    }

    private void EndDrag()
    {
        _pendingConceptClick = null;
        if (_gesture is { } gesture && !_panning && PreviewLine.Visibility != Visibility.Visible)
            RecordGeometry(gesture.Card.Element, gesture.Before);
        _gesture = null;
        _awaitingThreshold = false;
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
        CommandManager.InvalidateRequerySuggested();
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
        if (card is TableElementView table)
        {
            var model = table.Model;
            table.CellChanged += (row, column, before, after) =>
                Page.ChangeText(before, after, value => model.Cells[row][column] = value, $"编辑单元格 · 第 {row + 1} 行第 {column + 1} 列", model);
        }
        card.SizeChanged += (_, _) =>
        {
            RefreshLinks(card);
            if (card == Table) UpdateTableTools();
        };
        World.Children.Add(card);
        return card;
    }

    private void ShowDetails(CanvasElementView? card)
    {
        Details.ShowElement(card?.Element);
        if (card is ConceptNodeView && !DetailsVisible) Host?.RequestDetails(this, automatic: true);
    }

    private void SelectElement(CanvasElementView? card, bool showDetails = true)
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
        if (card != null && card.Element != Details.CurrentConcept) Page.EndBodySession();
        _selected = card;
        if (showDetails) ShowDetails(card);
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
        var node = concept.Node;
        if (!cancel && title.Length > 0 && title != node.Name)
        {
            if (!_creating) Page.ChangeText(node.Name, title, value => node.Name = value, CanvasPageController.TitleEdit + " · " + node.Name + " → " + title, node);
            node.Name = title;
            if (_creating) Page.RefreshHistoryNames();
            Details.ShowElement(node);
        }
        concept.ShowTitle();
    }

    internal void TogglePanel()
    {
        Host?.RequestDetails(this, toggle: true);
        Viewport.Focus();
    }

    private void ReturnToCanvas(object? sender, EventArgs e)
    {
        Page.EndBodySession();
        Viewport.Focus();
    }

    private void HandleKey(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Escape && CancelActiveGesture()) { e.Handled = true; return; }
        if (_editor != null)
        {
            if (e.Key is not (Key.Enter or Key.Escape)) return;
            FinishEditing(e.Key == Key.Escape);
            Viewport.Focus();
        }
        else if (TableKey(e)) { e.Handled = true; return; }
        else if (Table?.Editor != null) return;
        else if (Keyboard.Modifiers == ModifierKeys.Control && e.Key is Key.Z or Key.Y)
        {
            NavigateHistory(e.Key == Key.Y);
        }
        else if ((IsPlacing || ToolChoices.IsVisible) && e.Key == Key.Escape) CancelPlacement();
        else if (e.Key == Key.E && Keyboard.Modifiers == ModifierKeys.Control && Details.CurrentConcept != null)
        {
            if (!e.IsRepeat)
            {
                if (!DetailsVisible) TogglePanel();
                Details.ToggleReading();
            }
        }
        else if (e.Key == Key.Escape) SelectElement(null);
        else return;
        e.Handled = true;
    }
}
