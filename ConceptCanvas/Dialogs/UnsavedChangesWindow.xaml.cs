using System.IO;
using System.Windows;

namespace ConceptCanvas.Dialogs;

public partial class UnsavedChangesWindow : Window
{
    public bool SaveRequested { get; private set; }

    internal Func<bool>? SaveText { get; set; }

    public UnsavedChangesWindow(string title, string path)
    {
        InitializeComponent();
        // 长路径优先保留末尾目录和文件名，悬停可查看完整路径。
        TargetPath.Text = path.Length <= 70 ? path : "…" + path[^65..];
        TargetPath.ToolTip = path;
        if (string.IsNullOrWhiteSpace(path)) TargetPath.Visibility = Visibility.Collapsed;
        FileName.Text = title;
        FileName.ToolTip = title;
    }

    private void Save(object sender, RoutedEventArgs e)
    {
        try
        {
            if (SaveText?.Invoke() == false)
            {
                DialogResult = false;
                return;
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or NotSupportedException or ArgumentException)
        {
            SaveError.Text = "保存失败，修改仍保留。请重试或取消。\n" + ex.Message;
            SaveError.Visibility = Visibility.Visible;
            CancelButton.Focus();
            return;
        }
        SaveRequested = true;
        DialogResult = true;
    }

    private void Discard(object sender, RoutedEventArgs e) => DialogResult = true;
}
