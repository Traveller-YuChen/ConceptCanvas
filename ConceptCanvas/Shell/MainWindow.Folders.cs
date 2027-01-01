using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using ConceptCanvas.Workspace;
using Microsoft.Win32;

namespace ConceptCanvas.Shell;

public partial class MainWindow
{
    private string? _folder;
    private int _request;
    // 当前目录树的读取任务共用令牌。根目录切换成功后才取消旧树，关闭后不再接收请求。
    private CancellationTokenSource? _folderReads = new();

    private void RetireFolderTree(bool closing)
    {
        var previous = _folderReads;
        _folderReads = closing ? null : new CancellationTokenSource();
        previous?.Cancel();
        previous?.Dispose();
        _menuTarget = null;
        CancelCreation();
        ResetResults();
    }

    private record Entry(string Path, bool IsFolder);

    // 只同步已加载的目录，不为切换标签扫描磁盘。
    private void HighlightFile()
    {
        if (_folderReads == null || _folder == null) return;
        var current = _viewModel.TabManager.SelectedItem;
        string? path = current != null && _viewModel.PageManager.TryGetState(current.PageId, out var state)
            ? state?.Path : null;
        if (FolderTree.SelectedItem is TreeViewItem previous) previous.IsSelected = false;
        if (string.IsNullOrEmpty(path)) return;

        ItemsControl parent = FolderTree;
        foreach (var name in Path.GetRelativePath(_folder, path).Split(Path.DirectorySeparatorChar))
        {
            var item = parent.Items.OfType<TreeViewItem>().FirstOrDefault(row => row.Tag is Entry file &&
                string.Equals(Path.GetFileName(file.Path), name, StringComparison.OrdinalIgnoreCase));
            if (item?.Tag is not Entry entry) return;
            if (!entry.IsFolder)
            {
                item.IsSelected = true;
                item.BringIntoView();
                return;
            }
            if (!item.IsExpanded) return;
            parent = item;
        }
    }

    private void ChangeFolder(object sender, RoutedEventArgs e) => ChooseFolder();

    private async void ChooseFolder(bool focusSearch = false)
    {
        var dialog = new OpenFolderDialog { Title = "打开资料文件夹" };
        if (_folder != null) dialog.InitialDirectory = _folder;
        if (dialog.ShowDialog(this) != true) return;
        await ReadFolderAsync(dialog.FolderName);
        if (focusSearch && FolderPanel.IsVisible) Query.Focus();
    }

    private void ToggleFolder()
    {
        ShowProject(!FolderPanel.IsVisible);
    }

    private void HideFolder(object sender, RoutedEventArgs e) => ToggleFolder();

    private async void RefreshFolder(object sender, RoutedEventArgs e)
    {
        if (_folder != null) await ReadFolderAsync(_folder);
    }

    private static Entry[] ListEntries(string path, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        var options = new EnumerationOptions
        {
            IgnoreInaccessible = false,
            AttributesToSkip = FileAttributes.Hidden | FileAttributes.System | FileAttributes.ReparsePoint
        };
        return new DirectoryInfo(path).EnumerateFileSystemInfos("*", options)
            .Where(item =>
            {
                token.ThrowIfCancellationRequested();
                return item is DirectoryInfo || WorkspaceNames.FileKind(item.Extension) != null;
            })
            .OrderByDescending(item => item is DirectoryInfo)
            .ThenBy(item => item.Name, StringComparer.CurrentCultureIgnoreCase)
            .Select(item => new Entry(item.FullName, item is DirectoryInfo)).ToArray();
    }

    // 只有最后一次选择的根目录可以替换当前列表。切换失败时保留旧目录。
    internal async Task ReadFolderAsync(string path, bool restoring = false)
    {
        if (_folderReads == null) return;
        var token = _folderReads.Token;
        int request = ++_request;
        Entry[] entries;
        try
        {
            entries = await Task.Run(() => ListEntries(path, token), token);
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { return; }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            if (token.IsCancellationRequested || request != _request) return;
            if (restoring) throw;
            ShowOperationError("读取文件夹", ex);
            return;
        }
        if (token.IsCancellationRequested || request != _request) return;
        RetireFolderTree(closing: false);
        Query.Clear();
        _folder = path;
        _viewModel.SetProject(path);
        FolderTitle.Text = new DirectoryInfo(path).Name;
        FolderTitle.ToolTip = path;
        FolderTree.Items.Clear();
        Populate(FolderTree, entries);
        HighlightFile();
        EmptyProject.Visibility = Visibility.Collapsed;
        ProjectTree.Visibility = Visibility.Visible;
        ShowProject(true);
    }

    private void Populate(ItemsControl parent, Entry[] entries, int? index = null)
    {
        if (entries.Length == 0)
            parent.Items.Add(new TreeViewItem { Header = "暂无可浏览的资料", IsEnabled = false });
        foreach (var entry in entries)
        {
            bool canvas = WorkspaceNames.FileKind(Path.GetExtension(entry.Path)) == EntryKind.Canvas;
            var row = new StackPanel { Orientation = Orientation.Horizontal };
            string shape = entry.IsFolder ? "M1,3 H6 L8,5 H15 V14 H1 Z M1,7 H15" :
                canvas ? "M1,2 H6 V7 H1 Z M10,9 H15 V14 H10 Z M3,7 V12 H10" :
                "M3,1 H10 L14,5 V15 H3 Z M10,1 V5 H14 M6,8 H11 M6,11 H10";
            var icon = new System.Windows.Shapes.Path
            {
                Data = System.Windows.Media.Geometry.Parse(shape),
                StrokeThickness = 1.2, Width = 22, Height = 16, VerticalAlignment = VerticalAlignment.Center
            };
            icon.SetResourceReference(System.Windows.Shapes.Shape.StrokeProperty, entry.IsFolder || canvas ?
                "Brush.TabHighlight" : "Brush.TextSecondary");
            row.Children.Add(icon);
            row.Children.Add(new TextBlock { Text = Path.GetFileName(entry.Path) });
            var item = new TreeViewItem { Header = row, Tag = entry, ToolTip = entry.Path };
            System.Windows.Automation.AutomationProperties.SetName(item, Path.GetFileName(entry.Path));
            if (entry.IsFolder)
            {
                item.Items.Add(new TreeViewItem { Header = "正在读取…", IsEnabled = false });
                item.Expanded += ExpandFolder;
            }
            else item.MouseDoubleClick += OpenTreeFile;
            if (index is int position) parent.Items.Insert(position, item);
            else parent.Items.Add(item);
        }
    }

    private async void ExpandFolder(object sender, RoutedEventArgs e)
    {
        if (sender is not TreeViewItem { Tag: Entry entry } item || sender != e.OriginalSource) return;
        if (_folderReads == null) return;
        var token = _folderReads.Token;
        item.Expanded -= ExpandFolder;
        var loading = new TaskCompletionSource();
        _loading[item] = loading;
        try
        {
            var entries = await Task.Run(() => ListEntries(entry.Path, token), token);
            if (token.IsCancellationRequested) return;
            item.Items.Clear();
            Populate(item, entries);
            if (item.IsSelected == false && FolderTree.SelectedItem == null) HighlightFile();
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            if (token.IsCancellationRequested) return;
            item.Items.Clear();
            item.Items.Add(new TreeViewItem { Header = "读取失败，展开重试", ToolTip = ex.Message, IsEnabled = false });
            item.Expanded += ExpandFolder;
        }
        finally
        {
            _loading.Remove(item);
            loading.SetResult();
        }
    }

    private async void OpenTreeFile(object sender, MouseButtonEventArgs e)
    {
        if (e.ChangedButton != MouseButton.Left || sender is not TreeViewItem { Tag: Entry file }) return;
        e.Handled = true;
        await OpenEntryAsync(file);
    }

    private async void FolderKeyDown(object sender, KeyEventArgs e)
    {
        if (e.OriginalSource is TextBox || e.Key != Key.Enter || FolderTree.SelectedItem is not TreeViewItem { Tag: Entry entry } item) return;
        e.Handled = true;
        if (e.IsRepeat) return;
        if (entry.IsFolder) item.IsExpanded = !item.IsExpanded;
        else await OpenEntryAsync(entry);
    }

    private async Task OpenEntryAsync(Entry entry)
    {
        try { await _viewModel.OpenLocalFileAsync(entry.Path); }
        catch (Exception ex) { ShowOperationError("打开 " + Path.GetFileName(entry.Path), ex); }
    }
}
