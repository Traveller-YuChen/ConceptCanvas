using ConceptCanvas.CanvasEditor;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;

namespace ConceptCanvas.Shell;

public partial class MainWindow
{
    private readonly Dictionary<TreeViewItem, TaskCompletionSource> _loading = new();
    private TreeViewItem? _menuTarget;
    private TreeViewItem? _creation;
    private int _creationId;

    private void ChooseCreateTarget(object sender, ContextMenuEventArgs e)
    {
        _menuTarget = null;
        foreach (var action in FolderTree.ContextMenu.Items.OfType<MenuItem>().Skip(3))
            action.IsEnabled = false;
        for (var node = e.OriginalSource as DependencyObject; node != null && node != FolderTree; node = GetParent(node))
        {
            if (node is TextBox) return;
            if (node is not TreeViewItem row) continue;
            _menuTarget = row;
            if (row.Tag is Entry entry && !IsBin(entry.Path))
                foreach (var action in FolderTree.ContextMenu.Items.OfType<MenuItem>().Skip(3))
                    action.IsEnabled = true;
            if (row.IsEnabled) row.IsSelected = true;
            break;
        }
    }

    private async void CreateFromMenu(object sender, RoutedEventArgs e) =>
        await StartCreationAsync((string)((MenuItem)sender).Tag, _menuTarget);

    private async void CreateFromBar(object sender, RoutedEventArgs e) =>
        await StartCreationAsync((string)((Button)sender).Tag,
            FolderTree.IsVisible ? FolderTree.SelectedItem as TreeViewItem : null);

    private void CancelCreation()
    {
        _creationId++;
        if (_creation != null)
        {
            if (ItemsControl.ItemsControlFromItemContainer(_creation) is { } owner)
            {
                owner.Items.Remove(_creation);
                if (owner.Items.Count == 0) Populate(owner, []);
            }
            _creation = null;
        }
    }

    private async Task StartCreationAsync(string kind, TreeViewItem? selected, Entry? rename = null)
    {
        if (_folder == null || selected != null && !selected.IsVisible) return;
        Query.Clear();
        ResetResults();
        CancelCreation();
        int id = _creationId;
        ItemsControl parent = rename == null && selected?.Tag is Entry { IsFolder: true } ? selected :
            selected == null ? FolderTree : ItemsControl.ItemsControlFromItemContainer(selected) ?? FolderTree;
        string directory = _folder;
        if (parent is TreeViewItem folder && folder.Tag is Entry entry)
        {
            directory = entry.Path;
            folder.IsExpanded = true;
            if (_loading.TryGetValue(folder, out var ready)) await ready.Task;
            if (id != _creationId || !folder.IsVisible || !folder.IsExpanded) return;
        }

        string suffix = rename != null ? (rename.IsFolder ? "" : Path.GetExtension(rename.Path)) : kind switch { "文本" => ".md", "画布" => CanvasFile.Extension, _ => "" };
        var input = new TextBox { FontSize = 12, Text = rename != null ? Path.GetFileName(rename.Path) : "未命名" + suffix, Style = (Style)FindResource("PanelInput"),
            Padding = new Thickness(4, 0, 4, 0), VerticalContentAlignment = VerticalAlignment.Center };
        System.Windows.Automation.AutomationProperties.SetName(input, rename == null ? "新建" + kind + "名称" : "重命名");
        var hint = new TextBlock { Text = "↳ " + new DirectoryInfo(directory).Name, FontSize = 11,
            TextTrimming = TextTrimming.CharacterEllipsis, ToolTip = directory };
        hint.SetResourceReference(ForegroundProperty, "Brush.TextSecondary");
        var error = new TextBlock { TextWrapping = TextWrapping.Wrap, FontSize = 12 };
        error.SetResourceReference(ForegroundProperty, "Brush.TextPrimary");
        var panel = new StackPanel();
        int indent = 0;
        for (var p = parent; p is TreeViewItem; p = ItemsControl.ItemsControlFromItemContainer(p)) indent += 14;
        void FitInput() => panel.Width = Math.Max(78, FolderPanel.ActualWidth - 58 - indent);
        FitInput();
        void Resize(object sender, SizeChangedEventArgs args) => FitInput();
        FolderPanel.SizeChanged += Resize;
        panel.Unloaded += (_, _) => FolderPanel.SizeChanged -= Resize;
        error.Visibility = Visibility.Collapsed;
        panel.Children.Add(hint);
        panel.Children.Add(input);
        panel.Children.Add(error);
        var row = new TreeViewItem { Header = panel };
        _creation = row;
        if (parent.Items.Count == 1 && parent.Items[0] is TreeViewItem { Tag: null, Header: "暂无可浏览的资料" })
            parent.Items.Clear();
        parent.Items.Insert(0, row);
        input.PreviewKeyDown += async (_, key) =>
        {
            if (key.Key is not (Key.Escape or Key.Enter)) return;
            key.Handled = true;
            if (key.IsRepeat || row != _creation) return;
            if (key.Key == Key.Escape) { CancelCreation(); parent.Focus(); return; }

            string path;
            try
            {
                if (rename != null)
                {
                    string name = input.Text;
                    if (suffix.Length > 0 && Path.GetExtension(name).Length == 0) name += suffix;
                    if (!name.EndsWith(suffix, StringComparison.OrdinalIgnoreCase))
                        throw new ArgumentException("请保留扩展名 " + suffix);
                    if (name == Path.GetFileName(rename.Path)) { CancelCreation(); return; }
                    ChangeEntry(rename.Path, rename.IsFolder, directory, name, "移动");
                    path = Path.Combine(directory, name);
                    parent.Items.Remove(selected!);
                }
                else path = CreateEntry(directory, input.Text, kind);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
            {
                error.Text = ex.Message;
                error.Visibility = Visibility.Visible;
                input.Focus();
                input.BringIntoView();
                return;
            }
            CancelCreation();
            // 保留已展开的兄弟目录，只插入新行。
            foreach (var old in parent.Items.OfType<TreeViewItem>().Where(i => i.Tag == null || Equals(i.ToolTip, path)).ToArray())
                parent.Items.Remove(old);
            var created = new Entry(path, kind == "文件夹");
            int index = parent.Items.OfType<TreeViewItem>().Count(i => i.Tag is Entry other &&
                (other.IsFolder != created.IsFolder ? other.IsFolder :
                 StringComparer.CurrentCultureIgnoreCase.Compare(Path.GetFileName(other.Path), Path.GetFileName(path)) < 0));
            Populate(parent, [created], index);
            var item = (TreeViewItem)parent.Items[index];
            item.IsSelected = true;
            item.BringIntoView();
            if (created.IsFolder || rename != null) { item.Focus(); return; }
            try { await _viewModel.OpenLocalFileAsync(path); }
            catch (Exception ex) { ShowOperationError("文件已创建，打开失败：" + path, ex); }
        };
        input.TextChanged += (_, _) => error.Visibility = Visibility.Collapsed;
        FolderTree.UpdateLayout();
        row.BringIntoView();
        await Dispatcher.InvokeAsync(() =>
        {
            if (_creation != row) return;
            input.Focus();
            input.Select(0, input.Text.Length - suffix.Length);
        }, System.Windows.Threading.DispatcherPriority.Input);
    }

    private string CreateEntry(string directory, string name, string kind)
    {
        string path = AvailablePath(directory, name, kind);
        if (kind == "文件夹") Directory.CreateDirectory(path);
        else if (kind == "画布") CanvasFile.Write(path, [], [], 0, 0, 1, overwrite: false);
        else File.Open(path, FileMode.CreateNew, FileAccess.Write, FileShare.None).Dispose();
        return path;
    }

    private string AvailablePath(string directory, string name, string kind)
    {
        if (string.IsNullOrWhiteSpace(name) || name != name.Trim() || name.EndsWith('.') ||
            name.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0)
            throw new ArgumentException("请输入单个名称，首尾不能有空格，末尾不能有点。");
        string stem = name.Split('.')[0].TrimEnd().ToUpperInvariant();
        if (stem is "CON" or "NUL" or "PRN" or "AUX" or "CONIN$" or "CONOUT$" ||
            (stem.Length == 4 && stem[..3] is "COM" or "LPT" && "123456789¹²³".Contains(stem[3])))
            throw new ArgumentException("请避开系统保留名。");
        if (kind != "文件夹")
        {
            string ext = Path.GetExtension(name).ToLowerInvariant();
            if (ext.Length == 0) name += kind == "画布" ? CanvasFile.Extension : ".md";
            else if (kind == "画布" ? ext != CanvasFile.Extension : ext is not (".md" or ".txt" or ".log"))
                throw new ArgumentException(kind == "画布" ? "请使用 .ccanvas" : "请使用 .md、.txt 或 .log");
            if (string.IsNullOrWhiteSpace(Path.GetFileNameWithoutExtension(name)))
                throw new ArgumentException("请填写文件名。");
        }
        string path = Path.Combine(directory, name);
        if (_folder == null || !Directory.Exists(directory)) throw new IOException("目录已变化，请刷新。");
        for (var dir = new DirectoryInfo(directory); !string.Equals(dir.FullName, Path.TrimEndingDirectorySeparator(_folder),
            StringComparison.OrdinalIgnoreCase); dir = dir.Parent!)
            if (dir.Parent == null || dir.Attributes.HasFlag(FileAttributes.ReparsePoint))
                throw new IOException("目录已变化，请重新打开。");
        if (IsBin(path) || Directory.Exists(path) || File.Exists(path) || _viewModel.Navigation.OpenPages.Any(tab =>
            _viewModel.PageManager.TryGetState(tab.PageId, out var state) &&
            string.Equals(state?.Path, path, StringComparison.OrdinalIgnoreCase)))
            throw new IOException("名称已被使用，请换一个。");

        return path;
    }
}
