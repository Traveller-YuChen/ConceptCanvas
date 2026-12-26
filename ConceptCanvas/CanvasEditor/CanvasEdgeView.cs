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
    public Border From { get; }
    public Border To { get; }

    public CanvasEdgeView(CanvasEdge edge, Border from, Border to)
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

    private static Point Center(Border card) => new(GetLeft(card) + card.ActualWidth / 2,
        GetTop(card) + card.ActualHeight / 2);

    private static Point Boundary(Border card, Point toward)
    {
        var center = Center(card);
        var d = toward - center;
        double ratio = Math.Max(Math.Abs(d.X) / (card.ActualWidth / 2 + 3),
                                Math.Abs(d.Y) / (card.ActualHeight / 2 + 3));
        return ratio < 0.001 ? center : center + d / ratio;
    }

    public void Draw(double offset)
    {
        var a = Center(From);
        var b = Center(To);
        var direction = b - a;
        Visibility = direction.Length < 1 ? Visibility.Collapsed : Visibility.Visible;
        if (Visibility == Visibility.Collapsed) return;
        direction.Normalize();
        var control = a + (b - a) / 2 + new Vector(-direction.Y, direction.X) * offset;
        var start = Boundary(From, control);
        var end = Boundary(To, control);
        _curve.Figures.Clear();
        _curve.Figures.Add(new PathFigure(start, new[] { new QuadraticBezierSegment(control, end, true) }, false));

        var tangent = end - control;
        if (tangent.Length < 1 || offset == 0) tangent = direction;
        tangent.Normalize();
        var tail = end - tangent * 10;
        var wing = new Vector(-tangent.Y, tangent.X) * 4.5;
        _arrow.Points = new PointCollection { end, tail + wing, tail - wing };

        LabelCenter = control + ((start - control) + (end - control)) / 4;
        _text.Text = Edge.Label;
        _label.ToolTip = Edge.Label;
        _label.Measure(new System.Windows.Size(double.PositiveInfinity, double.PositiveInfinity));
        SetLeft(_label, LabelCenter.X - _label.DesiredSize.Width / 2);
        SetTop(_label, LabelCenter.Y - _label.DesiredSize.Height / 2);
    }
}
