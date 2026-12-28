using ConceptCanvas.CanvasEditor;
using ConceptCanvas.Shell;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using Point = System.Windows.Point;

namespace ConceptCanvas.ResourceManagement;

// Keep the model in process. The drag data carries only a process-local format marker.
internal sealed record ResourceDrag(ImageResource? Image, CanvasTable? Table)
{
    internal ResourcePageView.Entry? Entry { get; init; }
    private static ResourceDrag? _active;
    private static readonly string Format = "ConceptCanvas.Resource." + Guid.NewGuid().ToString("N");
    internal static ResourceDrag? Read(IDataObject data) =>
        _active is { } current && data.GetDataPresent(Format, false) ? current : null;

    internal DragDropEffects Run(Window source)
    {
        if (_active != null) return DragDropEffects.None;
        _active = this;
        try
        {
            var data = new DataObject();
            data.SetData(Format, new System.IO.MemoryStream([1]), false);
            return DragDrop.DoDragDrop(source, data, DragDropEffects.Copy | DragDropEffects.Move);
        }
        finally { _active = null; }
    }
}

public partial class ResourcePageView
{
    private Point _press;

    private void EnableDrag(Button button, Entry entry)
    {
        button.PreviewMouseLeftButtonDown += (_, e) => _press = e.GetPosition(button);
        button.PreviewMouseMove += (_, e) => DragResource(button, entry, e);
    }

    private async void DragResource(Button button, Entry entry, MouseEventArgs e)
    {
        if (!button.IsMouseCaptured || e.LeftButton != MouseButtonState.Pressed || _shell == null || !Mutable(entry)) return;
        var delta = e.GetPosition(button) - _press;
        if (Math.Abs(delta.X) < SystemParameters.MinimumHorizontalDragDistance &&
            Math.Abs(delta.Y) < SystemParameters.MinimumVerticalDragDistance) return;

        var drag = new ResourceDrag(entry.Image, null) { Entry = entry };
        e.Handled = true;
        button.ReleaseMouseCapture();
        var source = Window.GetWindow(this);
        var shell = _shell;
        try { await RunDragAsync(shell, () => Task.FromResult(drag.Run(source))); }
        catch (Exception ex) { Status.Text = "拖放失败 · " + ex.Message; }
    }

    internal static async Task RunDragAsync(MainWindowViewModel shell, Func<Task<DragDropEffects>> run)
    {
        var previous = shell.TabManager.SelectedItem;
        var result = DragDropEffects.None;
        try { result = await run(); }
        finally
        {
            if (result == DragDropEffects.None && previous != null && previous != shell.TabManager.SelectedItem &&
                shell.TabManager.Tabs.Contains(previous))
                await shell.Navigation.SelectTabAsync(previous);
        }
    }
}
