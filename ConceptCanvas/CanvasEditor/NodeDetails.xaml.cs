using ConceptCanvas.TextEditor;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;

namespace ConceptCanvas.CanvasEditor;

public partial class NodeDetails : UserControl
{
    private CanvasBlockItem? _node;
    internal event Action<CanvasBlockItem, BodyDelta, bool>? BodyChanged;
    internal event Action? EndTyping;
    internal Func<CanvasBlockItem, bool, bool>? CanStepBody;
    internal Func<CanvasBlockItem, bool, bool>? StepBody;
    private bool _separateEdit;
    public event EventHandler? ReturnToCanvas;

    private const int LongBody = 4096;
    private int _revision;
    private bool _preparing;
    private double _cachedSize;
    private Task<MarkdownReader.Part[]>? _parts;
    internal Task PendingReading { get; private set; } = Task.CompletedTask;

    public NodeDetails()
    {
        InitializeComponent();
        BodyEditor.LostKeyboardFocus += (_, _) => EndTyping?.Invoke();
        BodyEditor.PreviewMouseDown += (_, _) => EndTyping?.Invoke();
        CommandManager.AddPreviewCanExecuteHandler(BodyEditor, (_, e) =>
        {
            if (e.Command != ApplicationCommands.Undo && e.Command != ApplicationCommands.Redo) return;
            e.CanExecute = _node != null && CanStepBody?.Invoke(_node, e.Command == ApplicationCommands.Redo) == true;
            e.Handled = true;
        });
        CommandManager.AddPreviewExecutedHandler(BodyEditor, (_, e) =>
        {
            if (e.Command == ApplicationCommands.Paste || e.Command == ApplicationCommands.Cut)
            {
                _separateEdit = true;
                BodyEditor.Dispatcher.BeginInvoke(new Action(() => _separateEdit = false));
            }
            if (e.Command != ApplicationCommands.Undo && e.Command != ApplicationCommands.Redo) return;
            if (_node != null) StepBody?.Invoke(_node, e.Command == ApplicationCommands.Redo);
            e.Handled = true;
        });
        TextScrolling.Attach(BodyEditor, () => BodyEditor.FontSize);
        TextScrolling.Attach(Reader, () => BodyEditor.FontSize);
        TextScrolling.Attach(LongReader, () => BodyEditor.FontSize, "LongScroll");
    }

    internal CanvasBlockItem? CurrentConcept => _node;

    internal void ShowElement(CanvasElement? element, string? hint = null)
    {
        if (_node != null && element is not CanvasBlockItem) return;
        DisplayElement(element, hint);
    }

    internal void RefreshConcept(int? caret = null)
    {
        if (_node is not { } node) return;
        if (caret == null) { DisplayElement(node, null); return; }
        bool reading = Reading;
        double offset = BodyEditor.VerticalOffset;
        InvalidateReading();
        _node = null;
        BodyEditor.Text = node.Body;
        BodyEditor.CaretIndex = Math.Min(caret.Value, BodyEditor.Text.Length);
        BodyEditor.ScrollToVerticalOffset(offset);
        _node = node;
        UpdateLabels();
        if (reading) SetReading(true);
    }

    internal void ClearConcept() => DisplayElement(null, null);

    private void DisplayElement(CanvasElement? element, string? hint)
    {
        var node = element as CanvasBlockItem;
        NoSelection.Text = hint ?? (element == null ? "单击一个概念节点，查看或编辑设定。" : $"{element.Caption}元素没有附加正文。");
        TitleLabel.Text = node?.Name ?? string.Empty;
        TitleLabel.ToolTip = node?.Name;
        if (ReferenceEquals(node, _node)) return;

        // Never carry undo history or text changes across nodes.
        bool resume = Reading;
        InvalidateReading();
        _node = null;
        BodyEditor.Text = node?.Body ?? string.Empty;
        BodyEditor.CaretIndex = 0;
        BodyEditor.ScrollToHome();
        _node = node;
        ContentArea.Visibility = node == null ? Visibility.Collapsed : Visibility.Visible;
        NoSelection.Visibility = node == null ? Visibility.Visible : Visibility.Collapsed;
        Mode.Visibility = ContentArea.Visibility;
        if (resume) SetReading(node != null);
        UpdateLabels();
    }

    private bool LongReading => !_preparing && LongReader.Visibility == Visibility.Visible;
    internal bool Reading => _preparing || Reader.Visibility == Visibility.Visible || LongReading;
    internal ScrollViewer LongScroll => (ScrollViewer)LongReader.Template.FindName("LongScroll", LongReader);

    private void PartLoaded(object sender, RoutedEventArgs e) => DisplayPart((RichTextBox)sender);

    private void PartChanged(object sender, DependencyPropertyChangedEventArgs e) => DisplayPart((RichTextBox)sender);

    private static void DisplayPart(RichTextBox box)
    {
        // A template can inherit its first DataContext before the change handler is attached.
        if (box.DataContext is not MarkdownReader.Part part || ReferenceEquals(box.Tag, part)) return;
        box.Document = part.Render();
        box.Tag = part;
    }

    internal void ShowSource()
    {
        if (Reading) SetReading(false);
        Reader.Document = null;
    }

    // Keep only the current node. VirtualizingStackPanel owns the visible and nearby groups.
    private void InvalidateReading()
    {
        _revision++;
        _parts = null;
        _preparing = false;
        Reader.Document = null;
        LongReader.ItemsSource = null;
        Reader.Visibility = LongReader.Visibility = Visibility.Collapsed;
        BodyEditor.Visibility = Visibility.Visible;
        Mode.Content = "阅读";
    }

    private void SetReading(bool read, bool focus = false)
    {
        if (_cachedSize != BodyEditor.FontSize)
        {
            InvalidateReading();
            _cachedSize = BodyEditor.FontSize;
        }
        bool useParts = read && BodyEditor.Text.Length >= LongBody;
        int revision = ++_revision;
        _preparing = false;
        if (useParts && LongReader.ItemsSource == null)
        {
            _preparing = true;
            Mode.Content = "取消";
            PendingReading = PrepareLongBody(BodyEditor.Text, _cachedSize, revision, focus);
            return;
        }
        if (read && !useParts && Reader.Document == null)
        {
            try
            {
                var document = MarkdownReader.Render(BodyEditor.Text, _cachedSize);
                document.PagePadding = new Thickness(0, 0, 8, 12);
                Reader.Document = document;
                Reader.ApplyTemplate();
                if (Reader.Template.FindName("PART_ContentHost", Reader) is ScrollViewer scroll)
                    scroll.ScrollToHome();
            }
            catch (Exception ex)
            {
                ReadingError(ex);
                return;
            }
        }
        DisplayMode(read, useParts, focus);
    }

    private async Task PrepareLongBody(string source, double size, int revision, bool focus)
    {
        try
        {
            // Leave the editor on screen during parsing and layout. WPF objects stay on the UI thread.
            _parts ??= Task.Run(() => MarkdownReader.Parts(source, size).ToArray());
            var parts = await _parts;
            if (revision != _revision) return;
            LongReader.Opacity = 0;
            LongReader.IsHitTestVisible = false;
            LongReader.Visibility = Visibility.Visible;
            LongReader.ItemsSource = parts;
            LongReader.ApplyTemplate();
            LongReader.UpdateLayout();
            LongScroll.ScrollToHome();
            await System.Windows.Threading.Dispatcher.Yield(System.Windows.Threading.DispatcherPriority.Loaded);
            if (revision != _revision) return;
            LongReader.UpdateLayout();
            _preparing = false;
            DisplayMode(true, true, focus && (IsKeyboardFocusWithin || Keyboard.FocusedElement == null));
            LongScroll.ScrollToHome();
            LongReader.UpdateLayout();
        }
        catch (Exception ex)
        {
            if (revision == _revision) ReadingError(ex);
        }
    }

    private void ReadingError(Exception ex)
    {
        InvalidateReading();
        DisplayMode(false, false, false);
        MessageBox.Show("无法生成阅读视图：" + ex.Message, "节点正文");
    }

    private void DisplayMode(bool read, bool useParts, bool focus)
    {
        LongReader.IsHitTestVisible = true;
        LongReader.Opacity = 1;
        BodyEditor.Visibility = read ? Visibility.Collapsed : Visibility.Visible;
        Reader.Visibility = read && !useParts ? Visibility.Visible : Visibility.Collapsed;
        LongReader.Visibility = useParts ? Visibility.Visible :
            LongReader.ItemsSource != null ? Visibility.Hidden : Visibility.Collapsed;
        Mode.Content = read ? "编辑" : "阅读";
        KeyHint.Text = read ? "按 Esc 返回编辑" : "按 Esc 返回画布";
        Placeholder.Text = read ? "暂无正文" : "在这里写下设定…";
        if (!focus) return;
        if (LongReading) LongReader.Focus();
        else if (Reading) Reader.Focus();
        else BodyEditor.Focus();
    }

    private void SwitchMode(object sender, RoutedEventArgs e) => ToggleReading();

    internal void ToggleReading()
    {
        if (_node == null) return;
        SetReading(!Reading, true);
    }

    private void BodyEdited(object sender, TextChangedEventArgs e)
    {
        if (_node == null) return;
        if (_parts != null || Reader.Document != null) InvalidateReading();
        string previous = _node.Body;
        _node.Body = BodyEditor.Text;
        UpdateLabels();
        var delta = BodyDelta.Capture(previous, _node.Body, e.Changes);
        BodyChanged?.Invoke(_node, delta, _separateEdit || delta.Inserted.Contains('\n') || delta.Removed.Contains('\n'));
        _separateEdit = false;
    }

    private void UpdateLabels()
    {
        int count = _node?.Body.Length ?? 0;
        LengthLabel.Text = _node == null ? string.Empty : $"{count} 字符";
        Placeholder.Visibility = count == 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    private void PanelKey(object sender, KeyEventArgs e)
    {
        if (BodyEditor.IsKeyboardFocusWithin && e.Key is Key.Left or Key.Right or Key.Up or Key.Down or
            Key.Home or Key.End or Key.PageUp or Key.PageDown) EndTyping?.Invoke();
        if (BodyEditor.IsKeyboardFocusWithin && Keyboard.Modifiers == ModifierKeys.Control && e.Key is Key.Z or Key.Y)
        {
            if (_node != null) StepBody?.Invoke(_node, e.Key == Key.Y);
        }
        else if (e.Key == Key.E && Keyboard.Modifiers == ModifierKeys.Control)
        {
            if (!e.IsRepeat) ToggleReading();
        }
        else if (e.Key == Key.Escape && Keyboard.Modifiers == ModifierKeys.None)
        {
            if (Reading) ToggleReading();
            else ReturnToCanvas?.Invoke(this, EventArgs.Empty);
        }
        else if (LongReading && Keyboard.Modifiers == ModifierKeys.None)
        {
            switch (e.Key)
            {
                case Key.PageDown: LongScroll.PageDown(); break;
                case Key.PageUp: LongScroll.PageUp(); break;
                case Key.Home: LongScroll.ScrollToTop(); break;
                case Key.End: LongScroll.ScrollToBottom(); break;
                case Key.Up: LongScroll.LineUp(); break;
                case Key.Down: LongScroll.LineDown(); break;
                default: return;
            }
        }
        else return;
        e.Handled = true;
    }
}
