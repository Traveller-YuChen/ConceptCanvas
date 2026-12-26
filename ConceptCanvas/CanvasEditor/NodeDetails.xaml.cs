using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;

namespace ConceptCanvas.CanvasEditor;

public partial class NodeDetails : UserControl
{
    private CanvasBlockItem? _node;
    public event EventHandler? BodyChanged;
    public event EventHandler? ReturnToCanvas;

    public NodeDetails() => InitializeComponent();

    internal void ShowNode(CanvasBlockItem? node)
    {
        TitleLabel.Text = node?.Name ?? string.Empty;
        TitleLabel.ToolTip = node?.Name;
        if (ReferenceEquals(node, _node)) return;

        // Never carry undo history or text changes across nodes.
        _node = null;
        BodyEditor.IsUndoEnabled = false;
        BodyEditor.Text = node?.Body ?? string.Empty;
        BodyEditor.IsUndoEnabled = true;
        BodyEditor.CaretIndex = 0;
        BodyEditor.ScrollToHome();
        _node = node;
        ContentArea.Visibility = node == null ? Visibility.Collapsed : Visibility.Visible;
        NoSelection.Visibility = node == null ? Visibility.Visible : Visibility.Collapsed;
        UpdateLabels();
    }

    private void BodyEdited(object sender, TextChangedEventArgs e)
    {
        if (_node == null) return;
        _node.Body = BodyEditor.Text;
        UpdateLabels();
        BodyChanged?.Invoke(this, EventArgs.Empty);
    }

    private void UpdateLabels()
    {
        int count = _node?.Body.Length ?? 0;
        LengthLabel.Text = _node == null ? string.Empty : $"{count} 字符";
        Placeholder.Visibility = count == 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    private void EditorKey(object sender, KeyEventArgs e)
    {
        if (e.Key != Key.Escape) return;
        ReturnToCanvas?.Invoke(this, EventArgs.Empty);
        e.Handled = true;
    }
}
