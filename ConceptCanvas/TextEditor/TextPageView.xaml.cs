using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;

namespace ConceptCanvas.TextEditor;

public partial class TextPageView : UserControl
{
    private ITextPageContent? _source;
    private bool _loading;

    public TextPageView()
    {
        InitializeComponent();
        Numbers.Attach(Editor);
        TextScrolling.Attach(Editor, () => Editor.FontSize);
        TextScrolling.Attach(Reader, () => Editor.FontSize);
        Editor.LayoutUpdated += RefreshGutterAfterLayout;
        DataContextChanged += SourceChanged;
        Editor.GotKeyboardFocus += (_, _) => Jump.Visibility = Visibility.Collapsed;
        Unloaded += (_, _) => Jump.Visibility = Visibility.Collapsed;
    }

    private void SourceChanged(object sender, DependencyPropertyChangedEventArgs e)
    {
        if (e.OldValue is INotifyPropertyChanged old) old.PropertyChanged -= SourceLoaded;
        _source = e.NewValue as ITextPageContent;
        if (e.NewValue is INotifyPropertyChanged current) current.PropertyChanged += SourceLoaded;
        ShowSource();
        UpdateMode();
        LoadText();
    }

    private void SourceLoaded(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(TextPageController.FilePath)) UpdateMode();
        if (e.PropertyName == nameof(ITextPageContent.Content)) LoadText();
    }

    private void UpdateMode()
    {
        bool markdown = _source is TextPageController text &&
            text.FilePath.EndsWith(".md", StringComparison.OrdinalIgnoreCase);
        Mode.Visibility = markdown ? Visibility.Visible : Visibility.Collapsed;
        if (!markdown) ShowSource();
    }

    internal void ShowSource()
    {
        if (Reader.Visibility != Visibility.Visible) return;
        Reader.Visibility = Visibility.Collapsed;
        Reader.Document = null;
        SourcePane.Visibility = Position.Visibility = Visibility.Visible;
        Mode.Content = "阅读";
        SourcePane.UpdateLayout();
        Editor.Focus();
    }

    private void SwitchMode(object sender, RoutedEventArgs e)
    {
        if (Mode.Visibility != Visibility.Visible) return;
        if (Reader.Visibility == Visibility.Visible) { ShowSource(); return; }
        try
        {
            RenderMarkdown();
        }
        catch (Exception ex)
        {
            MessageBox.Show("无法生成阅读视图：" + ex.Message, "Markdown 阅读");
            return;
        }
        SourcePane.Visibility = Visibility.Hidden;
        Jump.Visibility = Position.Visibility = Visibility.Collapsed;
        Mode.Content = "编辑";
        Reader.Visibility = Visibility.Visible;
        Reader.Focus();
    }

    private void RenderMarkdown()
    {
        var doc = MarkdownReader.Render(Editor.Text, Editor.FontSize);
        System.Windows.Data.BindingOperations.SetBinding(doc, System.Windows.Documents.FlowDocument.PagePaddingProperty,
            new System.Windows.Data.Binding(nameof(TextDisplaySettings.TextPadding)) { Source = TextDisplaySettings.Current });
        Reader.Document = doc;
    }

    private void LoadText()
    {
        _loading = true;
        try
        {
            Editor.IsUndoEnabled = false;
            Editor.Text = _source?.Content ?? string.Empty;
            Editor.CaretIndex = 0;
        }
        finally
        {
            Editor.IsUndoEnabled = true;
            _loading = false;
        }
        UpdatePosition();
    }

    private void Edited(object sender, TextChangedEventArgs e)
    {
        if (_loading || _source == null) return;
        if (e.Changes.Count == 1)
        {
            var change = e.Changes.First();
            _source.ReplaceText(change.Offset, change.RemovedLength, Editor.Text, change.AddedLength);
        }
        else
        {
            // Compound edits (e.g. drag and drop) can refer to several different offsets.
            _source.ReplaceText(0, _source.Content.Length, Editor.Text, Editor.Text.Length);
        }
        UpdatePosition();
    }

    private void SelectionMoved(object sender, RoutedEventArgs e) => UpdatePosition();

    private void UpdatePosition()
    {
        if (_loading || _source == null) return;
        var lines = _source.Lines;
        Numbers.Refresh(lines.Count);
        int row = lines.LineAt(Editor.CaretIndex);
        int column = Editor.CaretIndex - lines.Start(row);
        Position.Content = $"行 {row + 1} / {lines.Count}   列 {column + 1}";
    }

    private void HandleKey(object sender, KeyEventArgs e)
    {
        if (Keyboard.Modifiers == ModifierKeys.Control && e.Key == Key.E && Mode.IsVisible)
        {
            e.Handled = true;
            if (!e.IsRepeat) SwitchMode(this, e);
            return;
        }
        if (Keyboard.Modifiers == ModifierKeys.None && e.Key == Key.Escape && Reader.IsVisible)
        {
            e.Handled = true;
            ShowSource();
            return;
        }
        if (Keyboard.Modifiers == ModifierKeys.None && e.Key is Key.Up or Key.Down or Key.PageUp or Key.PageDown)
        {
            if (Editor.IsKeyboardFocused)
                Dispatcher.InvokeAsync(() => FollowCaret(e.Key), System.Windows.Threading.DispatcherPriority.Loaded);
            return;
        }
        if (e.Key == Key.G && Keyboard.Modifiers == ModifierKeys.Control)
        {
            GoToLine(this, e);
            e.Handled = true;
            return;
        }
        if (!Jump.IsVisible || _source == null || e.Key is not (Key.Enter or Key.Escape)) return;
        e.Handled = true;
        var lines = _source.Lines;
        if (e.Key == Key.Enter)
        {
            if (!int.TryParse(LineInput.Text, out int number) || number < 1 || number > lines.Count)
            {
                Range.Text = $"请输入 1 到 {lines.Count} 之间的行号";
                LineInput.SelectAll();
                return;
            }
            JumpToLine(number);
        }
        Jump.Visibility = Visibility.Collapsed;
        Editor.Focus();
    }

    private void JumpToLine(int number)
    {
        if (_source == null) return;
        Editor.Select(_source.Lines.Start(number - 1), 0);
        int visualLine = Editor.GetLineIndexFromCharacterIndex(Editor.CaretIndex);
        if (visualLine >= 0) Editor.ScrollToLine(visualLine);
    }

    private void GoToLine(object sender, RoutedEventArgs e)
    {
        if (_source == null) return;
        var lines = _source.Lines;
        ShowSource();
        Range.Text = $"跳转到行（1 – {lines.Count}）";
        Jump.Visibility = Visibility.Visible;
        LineInput.Text = (lines.LineAt(Editor.CaretIndex) + 1).ToString();
        LineInput.Focus();
        LineInput.SelectAll();
    }

    private void FollowCaret(Key key)
    {
        if (!Editor.IsKeyboardFocused) return;
        var caret = Editor.GetRectFromCharacterIndex(Editor.CaretIndex);
        if (caret.IsEmpty) return;
        double threshold = Math.Min(Editor.ViewportHeight * 0.18, caret.Height * 5);
        double shift = key is Key.Up or Key.PageUp
            ? Math.Min(0, caret.Top - threshold)
            : Math.Max(0, caret.Bottom + threshold - Editor.ViewportHeight);
        if (shift != 0) Editor.ScrollToVerticalOffset(Editor.VerticalOffset + shift);
    }

    private double _lastFontSize;

    private void RefreshGutterAfterLayout(object? sender, EventArgs e)
    {
        if (_lastFontSize == Editor.FontSize) return;
        _lastFontSize = Editor.FontSize;
        if (Reader.Document != null && Reader.Document.FontSize != _lastFontSize)
            RenderMarkdown();
        Numbers.Refresh(_source?.Lines.Count ?? 1);
    }
}
