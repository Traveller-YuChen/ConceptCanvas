using ConceptCanvas.TextEditor;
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
        Mode.Visibility = ContentArea.Visibility;
        if (Reading) SetReading(node != null);
        UpdateLabels();
    }

    internal bool Reading => Reader.Visibility == Visibility.Visible;

    internal void ShowSource()
    {
        if (Reading) SetReading(false);
    }

    private void SetReading(bool read)
    {
        if (read)
        {
            try
            {
                var document = MarkdownReader.Render(BodyEditor.Text, BodyEditor.FontSize);
                document.PagePadding = new Thickness(0, 0, 8, 12);
                Reader.Document = document;
            }
            catch (Exception ex)
            {
                SetReading(false);
                MessageBox.Show("无法生成阅读视图：" + ex.Message, "节点正文");
                return;
            }
        }
        else Reader.Document = null;
        BodyEditor.Visibility = read ? Visibility.Hidden : Visibility.Visible;
        Reader.Visibility = read ? Visibility.Visible : Visibility.Collapsed;
        Mode.Content = read ? "编辑" : "阅读";
        KeyHint.Text = read ? "按 Esc 返回编辑" : "按 Esc 返回画布";
        Placeholder.Text = read ? "暂无正文" : "在这里写下设定…";
    }

    private void SwitchMode(object sender, RoutedEventArgs e) => ToggleReading();

    internal void ToggleReading()
    {
        if (_node == null) return;
        SetReading(!Reading);
        if (Reading) Reader.Focus();
        else BodyEditor.Focus();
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

    private void PanelKey(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.E && Keyboard.Modifiers == ModifierKeys.Control)
        {
            if (!e.IsRepeat) ToggleReading();
        }
        else if (e.Key == Key.Escape && Keyboard.Modifiers == ModifierKeys.None)
        {
            if (Reading) ToggleReading();
            else ReturnToCanvas?.Invoke(this, EventArgs.Empty);
        }
        else return;
        e.Handled = true;
    }
}
