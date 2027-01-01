using ConceptCanvas.TextEditor;
using ConceptCanvas.Workspace;
using Microsoft.Win32;
using System.IO;
using System.Windows;

namespace ConceptCanvas.Dialogs;

public partial class DocumentConflictWindow : Window
{
    private readonly Action<DocumentConflictException> _confirm;
    private readonly Func<string, string?> _saveCopy;
    private DocumentConflictException _conflict;

    private DocumentConflictWindow(DocumentConflictException conflict,
        Action<DocumentConflictException> confirm, Func<string, string?> saveCopy)
    {
        _confirm = confirm;
        _saveCopy = saveCopy;
        _conflict = conflict;
        InitializeComponent();
        Target.Text = conflict.Target;
        Target.ToolTip = conflict.Target;
        ShowConflict();
    }

    // 只有原目标保存成功，关闭流程才能继续。
    internal static bool TrySave(Window owner, TextPageController page) =>
        TrySave(owner, page.Save, page.SaveConfirmed, path => { page.SaveCopy(path); return null; });

    internal static bool TrySave(Window owner, Action save, Action<DocumentConflictException> confirm,
        Func<string, string?> saveCopy)
    {
        try { save(); return true; }
        catch (DocumentConflictException conflict)
        {
            return new DocumentConflictWindow(conflict, confirm, saveCopy) { Owner = owner }.ShowDialog() == true;
        }
    }

    private void ShowConflict()
    {
        Heading.Text = _conflict.Message;
        ReplaceButton.Content = _conflict.Current.Missing ? "重新创建…" : "强制覆盖…";
        ReplaceButton.IsEnabled = Directory.Exists(Path.GetDirectoryName(_conflict.Target));
        if (!ReplaceButton.IsEnabled) ShowError("原目录不可用，请另存副本或恢复目录后重试。");
    }

    private void ShowError(string message)
    {
        ErrorText.Text = message;
        ErrorText.Visibility = Visibility.Visible;
        CancelButton.Focus();
    }

    private void Copy(object sender, RoutedEventArgs e)
    {
        string path = _conflict.Target;
        var dialog = new SaveFileDialog
        {
            Title = "另存副本 · 请选择新文件名",
            FileName = Path.GetFileNameWithoutExtension(path) + " - 副本" + Path.GetExtension(path),
            DefaultExt = Path.GetExtension(path),
            InitialDirectory = Directory.Exists(Path.GetDirectoryName(path)) ? Path.GetDirectoryName(path)! : "",
            OverwritePrompt = false
        };
        if (dialog.ShowDialog(this) != true) return;
        try
        {
            var warning = _saveCopy(dialog.FileName);
            MessageBox.Show(this, $"副本已保存到\n{dialog.FileName}\n\n原标签仍然打开。" +
                (warning == null ? "" : "\n\n" + warning), "另存副本");
            DialogResult = false;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            ShowError("副本未保存，请选择新的可写路径。\n" + ex.Message);
        }
    }

    private void Replace(object sender, RoutedEventArgs e)
    {
        string question = _conflict.Current.Missing
            ? "确认在原路径重新创建文件吗？如果文件已被移动，原位置将多出一份文件。"
            : "确认用当前编辑内容覆盖磁盘文件吗？外部修改将丢失。";
        if (MessageBox.Show(this, question + "\n\n" + _conflict.Target, "再次确认",
            MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.No) != MessageBoxResult.Yes) return;
        try
        {
            _confirm(_conflict);
            DialogResult = true;
        }
        catch (DocumentConflictException changed)
        {
            _conflict = changed;
            ShowConflict();
            ShowError("确认期间磁盘状态再次变化，未写入。请重新选择。");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            ShowError("未能保存。\n" + ex.Message);
        }
    }
}
