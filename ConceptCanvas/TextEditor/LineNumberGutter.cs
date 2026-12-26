using Brush = System.Windows.Media.Brush;
using Point = System.Windows.Point;
using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace ConceptCanvas.TextEditor;

public sealed class LineNumberGutter : FrameworkElement
{
    private TextBox? _editor;
    private readonly Typeface _typeface = new("Consolas");

    internal void Attach(TextBox editor)
    {
        _editor = editor;
        editor.SizeChanged += (_, _) => InvalidateVisual();
        editor.AddHandler(ScrollViewer.ScrollChangedEvent,
            new ScrollChangedEventHandler((_, _) => InvalidateVisual()), true);
        IsVisibleChanged += (_, _) => InvalidateVisual();
    }

    internal void Refresh(int count)
    {
        if (_editor == null) return;
        int digits = Math.Max(3, count.ToString().Length);
        Width = Math.Ceiling(digits * _editor.FontSize * 0.6) + 14;
        InvalidateVisual();
    }

    protected override void OnRender(DrawingContext drawing)
    {
        if (_editor is not { } editor || editor.DataContext is not ITextPageContent source ||
            !editor.IsVisible || !editor.IsArrangeValid || ActualHeight <= 0) return;

        int first = editor.GetFirstVisibleLineIndex();
        int last = Math.Min(editor.GetLastVisibleLineIndex(), editor.LineCount - 1);
        if (first < 0 || last < first) return;

        // Only draw logical line starts in the viewport. Wrapped continuations stay blank.
        int start = editor.GetCharacterIndexFromLineIndex(first);
        int end = editor.GetCharacterIndexFromLineIndex(last);
        if (start < 0 || end < start) return;
        var lines = source.Lines;
        int active = lines.LineAt(editor.CaretIndex);
        double dpi = VisualTreeHelper.GetDpi(this).PixelsPerDip;
        var normal = (Brush)FindResource("Brush.TextSecondary");
        var highlight = (Brush)FindResource("Brush.TabHighlight");
        for (int row = lines.LineAt(start); row < lines.Count && lines.Start(row) <= end; row++)
        {
            int offset = lines.Start(row);
            if (offset < start) continue;
            var rect = editor.GetRectFromCharacterIndex(offset);
            if (rect.IsEmpty) continue;
            var label = new FormattedText((row + 1).ToString(), CultureInfo.CurrentCulture,
                FlowDirection.LeftToRight, _typeface, editor.FontSize * 0.88,
                row == active ? highlight : normal, dpi);
            drawing.DrawText(label, new Point(ActualWidth - label.Width - 12,
                rect.Y + (rect.Height - label.Height) / 2));
        }
    }
}
