using System.Windows;
using System.Windows.Controls;
using Point = System.Windows.Point;
using Brushes = System.Windows.Media.Brushes;

namespace ConceptCanvas.CanvasEditor;

internal abstract class CanvasElementView : Border
{
    internal CanvasElement Element { get; }
    internal Rect Bounds => new(Canvas.GetLeft(this), Canvas.GetTop(this), ActualWidth, ActualHeight);
    internal Point Center => new(Bounds.X + Bounds.Width / 2, Bounds.Y + Bounds.Height / 2);

    protected CanvasElementView(CanvasElement element)
    {
        Element = element;
        DataContext = element;
        BorderThickness = new Thickness(2);
        SetResourceReference(BackgroundProperty, "Brush.TopBarBackground");
        Highlight(false);
        Place();
    }

    internal void Place()
    {
        Canvas.SetLeft(this, Element.X);
        Canvas.SetTop(this, Element.Y);
    }

    internal void Highlight(bool selected) =>
        SetResourceReference(BorderBrushProperty, selected ? "Brush.TabHighlight" : "Brush.TabToggleBorder");

    internal static CanvasElementView Create(CanvasElement element) => element switch
    {
        CanvasBlockItem node => new ConceptNodeView(node),
        CanvasImage image => new ImageElementView(image),
        CanvasTable table => new TableElementView(table),
        _ => throw new NotSupportedException("未知画布元素。")
    };
}

internal sealed class ConceptNodeView : CanvasElementView
{
    internal CanvasBlockItem Node => (CanvasBlockItem)Element;

    internal ConceptNodeView(CanvasBlockItem node) : base(node)
    {
        MinWidth = 140;
        MaxWidth = 320;
        MinHeight = 48;
        Padding = new Thickness(14, 8, 14, 8);
        CornerRadius = new CornerRadius(9);
        ShowTitle();
    }

    internal void ShowTitle() => Child = new TextBlock
    {
        Text = Node.Name, FontSize = 15, FontWeight = FontWeights.SemiBold,
        TextAlignment = TextAlignment.Center, VerticalAlignment = VerticalAlignment.Center,
        TextWrapping = TextWrapping.Wrap, IsHitTestVisible = false
    };

    internal TextBox CreateEditor()
    {
        var editor = new TextBox
        {
            Text = Node.Name, FontSize = 15, FontWeight = FontWeights.SemiBold,
            TextAlignment = TextAlignment.Center, VerticalAlignment = VerticalAlignment.Center,
            Background = Brushes.Transparent, BorderThickness = new Thickness(0), TextWrapping = TextWrapping.Wrap
        };
        editor.SetResourceReference(TextBox.ForegroundProperty, "Brush.TextPrimary");
        Child = editor;
        return editor;
    }
}
