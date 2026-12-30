using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Shapes;
using Point = System.Windows.Point;
using Brushes = System.Windows.Media.Brushes;

namespace ConceptCanvas.CanvasEditor;

// The whole edge uses world coordinates, just like the cards on the layer above.
internal sealed class CanvasEdgeView : Canvas
{
    private static readonly double[] LabelPositions = [.5, .4, .6, .3, .7];
    private readonly PathGeometry _curve = new();
    private readonly System.Windows.Shapes.Path _line = new() { StrokeThickness = 1.8 };
    private readonly Polygon _arrow = new();
    private readonly TextBlock _text = new() { FontSize = 13, TextTrimming = TextTrimming.CharacterEllipsis };
    private readonly Border _label = new()
    {
        Padding = new Thickness(7, 2, 7, 2), CornerRadius = new CornerRadius(5), MaxWidth = 180
    };

    public Point LabelCenter { get; private set; }
    public CanvasEdge Edge { get; }
    public CanvasElementView From { get; }
    public CanvasElementView To { get; }

    public CanvasEdgeView(CanvasEdge edge, CanvasElementView from, CanvasElementView to)
    {
        Edge = edge;
        From = from;
        To = to;
        _line.Data = _curve;
        _label.Child = _text;
        _text.IsHitTestVisible = false;
        Children.Add(new System.Windows.Shapes.Path { Data = _curve, Stroke = Brushes.Transparent, StrokeThickness = 14 });
        Children.Add(_line);
        Children.Add(_arrow);
        Children.Add(_label);
        Highlight(false);
    }

    public void Highlight(bool selected)
    {
        string ink = selected ? "Brush.TabHighlight" : "Brush.TextSecondary";
        _line.SetResourceReference(Shape.StrokeProperty, ink);
        _line.StrokeThickness = selected ? 2.8 : 1.8;
        _arrow.SetResourceReference(Shape.FillProperty, ink);
        _text.SetResourceReference(TextBlock.ForegroundProperty, ink);
        _label.SetResourceReference(Border.BackgroundProperty,
            selected ? "Brush.ButtonHoverBackground" : "Brush.WorkspaceBackground");
        SetZIndex(this, selected ? 1 : 0);
    }

    private static Point Boundary(CanvasElementView card, Point toward)
    {
        var center = card.Center;
        var d = toward - center;
        double ratio = Math.Max(Math.Abs(d.X) / (card.ActualWidth / 2 + 3),
                                Math.Abs(d.Y) / (card.ActualHeight / 2 + 3));
        return ratio < 0.001 ? center : center + d / ratio;
    }

    public void Draw(double offset)
    {
        var a = From.Center;
        var b = To.Center;
        var direction = b - a;
        Visibility = direction.Length < 1 ? Visibility.Collapsed : Visibility.Visible;
        if (Visibility == Visibility.Collapsed) return;
        direction.Normalize();
        _text.Text = Edge.Label;
        _label.ToolTip = Edge.Label;
        _label.Measure(new System.Windows.Size(double.PositiveInfinity, double.PositiveInfinity));
        _curve.Figures.Clear();

        // Bend around the midpoint of the exposed span, not the two element centres.
        var first = Boundary(From, b);
        var last = Boundary(To, a);
        var control = first + (last - first) / 2 + new Vector(-direction.Y, direction.X) * offset;
        var start = Boundary(From, control);
        var end = Boundary(To, control);
        var tangent = end - control;
        if (tangent.Length > 1 && Vector.Multiply(last - first, direction) > 12 &&
            !From.Bounds.Contains(control) && !To.Bounds.Contains(control) && PlaceArrow(end, tangent))
        {
            foreach (double t in LabelPositions)
            {
                var point = control + (start - control) * ((1 - t) * (1 - t)) + (end - control) * (t * t);
                var bounds = LabelBounds(point);
                bounds.Inflate(2, 2);
                if (From.Bounds.IntersectsWith(bounds) || To.Bounds.IntersectsWith(bounds) ||
                    new Rect(end, end - tangent / tangent.Length * 11).IntersectsWith(bounds)) continue;
                _curve.Figures.Add(new PathFigure(start, new[] { new QuadraticBezierSegment(control, end, true) }, false));
                PlaceLabel(point);
                return;
            }
        }
        RouteOutside(direction, offset);
    }

    internal Rect LabelBounds(Point center) => new(center.X - _label.DesiredSize.Width / 2,
        center.Y - _label.DesiredSize.Height / 2, _label.DesiredSize.Width, _label.DesiredSize.Height);

    private void PlaceLabel(Point center)
    {
        LabelCenter = center;
        var bounds = LabelBounds(center);
        SetLeft(_label, bounds.Left);
        SetTop(_label, bounds.Top);
    }

    private bool PlaceArrow(Point end, Vector tangent)
    {
        tangent.Normalize();
        var tail = end - tangent * 10;
        var wing = new Vector(-tangent.Y, tangent.X) * 4.5;
        _arrow.Points = new PointCollection { end, tail + wing, tail - wing };
        var bounds = new Rect(tail + wing, tail - wing);
        bounds.Union(end);
        return !bounds.IntersectsWith(From.Bounds) && !bounds.IntersectsWith(To.Bounds);
    }

    // When the gap cannot fit the caption, use a lane beyond both rectangles.
    private void RouteOutside(Vector direction, double offset)
    {
        var a = From.Bounds;
        var b = To.Bounds;
        bool vertical = a.Bottom <= b.Top || b.Bottom <= a.Top;
        if (!vertical && a.Right > b.Left && b.Right > a.Left)
            vertical = Math.Abs(direction.Y) >= Math.Abs(direction.X);
        double sign = (vertical ? -direction.Y : direction.X) * offset < 0 ? -1 : 1;
        var normal = vertical ? new Vector(sign, 0) : new Vector(0, sign);
        double Extent(Rect r) => vertical ? r.Width / 2 : r.Height / 2;
        var start = From.Center + normal * (Extent(a) + 3);
        var end = To.Center + normal * (Extent(b) + 3);
        var size = _label.DesiredSize;
        double gap = 18 + (vertical ? size.Width : size.Height) / 2 + Math.Abs(offset);
        double delta = Vector.Multiply(end - start, normal);
        var p = start + normal * (Math.Max(delta, 0) + gap);
        var q = end + normal * (Math.Max(-delta, 0) + gap);
        _curve.Figures.Add(new PathFigure(start, new PathSegment[] {
            new LineSegment(p, true), new LineSegment(q, true), new LineSegment(end, true)
        }, false));
        PlaceArrow(end, -normal);
        PlaceLabel(p + (q - p) / 2);
    }
}
