using System.IO;
using System.Windows;
using System.Windows.Controls;

namespace ConceptCanvas.ResourceManagement;

public partial class ImportConflictWindow : Window
{
    internal Decision Result { get; private set; } = new(ImportChoice.Cancel);
    private readonly ImportConflict _conflict;

    internal ImportConflictWindow(ImportConflict conflict)
    {
        InitializeComponent();
        _conflict = conflict;
        var incoming = conflict.Incoming;
        var old = conflict.Existing;
        var info = new FileInfo(conflict.Source);
        Heading.Text = conflict.Kind + (incoming.Checksum == old.Checksum ? " · 文件内容相同" : " · 文件内容不同");
        Replace.Content = conflict.Project ? "替换项目引用" : "替换原文件";
        if (incoming.Width > 0)
        {
            Preview(Incoming,conflict.Source);
            try { Preview(Existing,LibraryRoot.ImageFile(ResourceManager.Shared.Root,old.RelativePath)); }
            catch (IOException) { }
        }
        Incoming.Text = $"{incoming.Name}\n{conflict.Source}\n{incoming.Width} × {incoming.Height}\n{info.Length:N0} 字节 · {info.LastWriteTime:yyyy-MM-dd HH:mm}";
        if (incoming.Width == 0)
            Incoming.Text = $"{incoming.Name}\n{conflict.Source}\n{info.Length:N0} 字节 · {info.LastWriteTime:yyyy-MM-dd HH:mm}";
        Existing.Text = $"{old.Caption}\n{old.Folder}\n{old.RelativePath}\n{conflict.Comparison}";
        NewName.Text = conflict.Suggested;
        NewName.Visibility = Rename.Visibility = conflict.Kind.EndsWith("同名") ? Visibility.Visible : Visibility.Collapsed;
        Replace.Visibility = conflict.CanReplace ? Visibility.Visible : Visibility.Collapsed;
        Reuse.Visibility = conflict.CanReuse ? Visibility.Visible : Visibility.Collapsed;
        Keep.Visibility = conflict.Kind == "内容重复" ? Visibility.Visible : Visibility.Collapsed;
        Hint.Text = incoming.Width == 0 && conflict.CanReplace && !conflict.Project ?
            "替换会更新关联项目使用的原件，旧文件留在回收站。请先关闭正在编辑的文件。" :
            conflict.CanReplace ? conflict.Project ? "替换只更改项目引用，原件仍保留在全局库。"
            : "替换会更新所有使用此 ID 的画布。旧文件可在历史版本中查看。" :
            conflict.Kind == "内容唯一" ? "按内容唯一时，改名不能消除重复。" :
            conflict.Kind == "全局同名" ? "项目导入不覆盖全局原件。这里仅修改全局名称，保留项目显示名。" :
            conflict.Kind == "同名" ? "当前文件同内容、位于下级目录或存在多个匹配项，不能直接替换。" :
            "复用将引用已有原件，保留副本将分配新 ID。";
    }

    private static void Preview(TextBlock label,string file)
    {
        try
        {
            using var input = File.OpenRead(file);
            var preview = new System.Windows.Media.Imaging.BitmapImage();
            preview.BeginInit();
            preview.CacheOption=System.Windows.Media.Imaging.BitmapCacheOption.OnLoad;
            preview.DecodePixelWidth=280;
            preview.StreamSource=input;
            preview.EndInit();
            preview.Freeze();
            ((StackPanel)label.Parent).Children.Insert(1,new System.Windows.Controls.Image {Source=preview,Height=136,Margin=new Thickness(0,0,0,8)});
        }
        catch (Exception ex) when (ex is IOException or NotSupportedException or UnauthorizedAccessException or ArgumentException) { }
    }

    private void Choose(object sender, RoutedEventArgs e)
    {
        var choice = Enum.Parse<ImportChoice>((string)((Button)sender).Tag);
        if (choice == ImportChoice.Rename)
        {
            try
            {
                string name = NewName.Text.Trim();
                LibraryRoot.ValidateName(name);
                if (!Path.GetExtension(name).Equals(Path.GetExtension(_conflict.Incoming.Name), StringComparison.OrdinalIgnoreCase)
                    || name.Equals(_conflict.Existing.Caption, StringComparison.OrdinalIgnoreCase))
                    throw new IOException("请输入不同的名称并保留扩展名。");
            }
            catch (IOException ex) { MessageBox.Show(this, ex.Message); return; }
        }
        Result = new(choice, NewName.Text.Trim(), Repeat.IsChecked == true);
        DialogResult = true;
    }
}
