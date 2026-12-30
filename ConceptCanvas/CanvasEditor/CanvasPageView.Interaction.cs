using System.Windows;
using System.Windows.Input;
using System.Windows.Threading;

namespace ConceptCanvas.CanvasEditor;

public partial class CanvasPageView
{
    private Shell.MainWindow? _owner;
    private bool _detailsFocused;

    internal bool GestureActive => _drag != null;

    internal void PrepareSave()
    {
        if (GestureActive) throw new InvalidOperationException("请先结束或取消画布拖动。");
        CommitTitle();
    }

    private void InitializeInteraction()
    {
        Details.GotKeyboardFocus += (_, _) =>
        {
            _detailsFocused = true;
            Table?.CommitCell();
        };
        Viewport.GotKeyboardFocus += (_, _) => _detailsFocused = false;
        Loaded += (_, _) =>
        {
            _owner = Host;
            Dispatcher.InvokeAsync(RestoreInput, DispatcherPriority.Input);
        };
    }

    private void RestoreInput()
    {
        if (!IsLoaded || !IsVisible || _owner?.CurrentPageHost.Content != this ||
            IsKeyboardFocusWithin || Details.IsKeyboardFocusWithin || RelationPanel.IsKeyboardFocusWithin) return;
        if (RelationPanel.IsVisible)
        {
            RelationText.Focus();
            return;
        }
        // Never redirect keystrokes from search, a dialog or an unrelated tool.
        if (Keyboard.FocusedElement is { } focused && focused != _owner && !_owner.MainTabStrip.IsKeyboardFocusWithin) return;
        if (_detailsFocused)
        {
            if (!Details.IsVisible || Details.CurrentConcept == null) return;
            if (Details.BodyEditor.IsVisible && Details.BodyEditor.Focus()) return;
            if (Details.Reader.IsVisible && Details.Reader.Focus()) return;
            if (Details.LongReader.IsVisible) Details.LongReader.Focus();
            return;
        }
        Viewport.Focus();
    }
}
