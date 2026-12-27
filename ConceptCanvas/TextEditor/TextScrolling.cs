using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Threading;

namespace ConceptCanvas.TextEditor;

internal static class TextScrolling
{
    // Accumulate high-resolution input until the next frame instead of losing queued deltas.
    internal static void Attach(Control host, Func<double> fontSize, string part = "PART_ContentHost")
    {
        double pending = 0;
        bool scheduled = false;
        host.PreviewMouseWheel += (_, e) =>
        {
            if (Keyboard.Modifiers != ModifierKeys.None ||
                host.Template.FindName(part, host) is not ScrollViewer scroll || scroll.ScrollableHeight <= 0) return;
            e.Handled = true;
            double step = Math.Min(scroll.ViewportHeight * .75, fontSize() * 14);
            pending -= step * e.Delta / Mouse.MouseWheelDeltaForOneLine;
            if (scheduled) return;
            scheduled = true;
            host.Dispatcher.InvokeAsync(() =>
            {
                scheduled = false;
                double distance = pending;
                pending = 0;
                if (host.IsVisible) scroll.ScrollToVerticalOffset(scroll.VerticalOffset + distance);
            }, DispatcherPriority.Render);
        };
    }
}
