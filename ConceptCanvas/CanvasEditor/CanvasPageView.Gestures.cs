using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using Point = System.Windows.Point;

namespace ConceptCanvas.CanvasEditor;

public partial class CanvasPageView
{
    private MouseButton? _drag;
    private bool _panning;
    private bool _panMoved;
    private ConceptNodeView? _pendingConceptClick;
    private Point _last;
    private (CanvasElementView Card, Geometry Before)? _gesture;
    private Matrix _panStart;
    private bool _awaitingThreshold;

    internal bool GestureActive => _drag != null;

    private void BeginPan(MouseButton button, Point position)
    {
        if (button == MouseButton.Left && Host?.ClearSelectionOnPan != false) SelectElement(null);
        _panStart = Camera.Matrix;
        StartDrag(button, position, trackGeometry: false);
        if (_drag == null) return;
        _panning = true;
        _panMoved = false;
        Viewport.Cursor = Cursors.Hand;
    }

    private void StartDrag(MouseButton button, Point position, bool trackGeometry = true)
    {
        if (!Viewport.CaptureMouse()) return;
        HistoryEdges.Children.Clear();
        _drag = button;
        CommandManager.InvalidateRequerySuggested();
        _last = position;
        if (trackGeometry && button == MouseButton.Left && _selected != null)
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
        if (_awaitingThreshold)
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
        // 松开可能早于最后一次 MouseMove。框选和连线直接使用松开点。
        if (position != _last && _boxOrigin == null && PreviewLine.Visibility != Visibility.Visible)
            DragTo(position);
        var clicked = _pendingConceptClick;
        if (_panning && _drag == MouseButton.Left && !_panMoved)
        {
            Page.EndBodySession();
            SelectElement(null);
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
        if (e.OriginalSource == Viewport && GestureActive) EndDrag();
    }

    private void EndDrag()
    {
        _pendingConceptClick = null;
        if (_gesture is { } gesture)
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

    internal bool CancelActiveGesture()
    {
        if (_drag == null) return false;

        if (_panning) ApplyCamera(_panStart);
        else if (_gesture is { } gesture)
        {
            gesture.Before.Apply(gesture.Card.Element);
            SyncCard(gesture.Card);
            RefreshLinks(gesture.Card);
            RefreshImages();
        }
        _gesture = null;
        EndDrag();
        UpdateElementCount();
        return true;
    }
}
