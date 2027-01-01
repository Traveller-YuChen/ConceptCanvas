using ConceptCanvas.CanvasEditor;
using ConceptCanvas.TextEditor;
using ConceptCanvas.ResourceManagement;
using Microsoft.Win32;
using ConceptCanvas.Workspace;
using System.IO;
using System.Windows;
using System.Windows.Controls;

namespace ConceptCanvas.Shell;

public partial class MainWindow
{
    private const string BinName = ".概念画布回收站";
    private static bool Same(string a, string b) => string.Equals(a, b, StringComparison.OrdinalIgnoreCase);
    private bool IsBin(string path) => _folder != null && Same(path, Path.Combine(_folder, BinName));
    private static bool Within(string path, string folder) => Same(path, folder) ||
        path.StartsWith(Path.TrimEndingDirectorySeparator(folder) + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase);

    private async void RenameItem(object sender, RoutedEventArgs e)
    {
        if (_menuTarget?.Tag is Entry item && !IsBin(item.Path))
            await StartCreationAsync(Kind(item.IsFolder, item.Path), _menuTarget, item);
    }

    private static EntryKind Kind(bool folder, string path) => folder ? EntryKind.Folder :
        WorkspaceNames.FileKind(Path.GetExtension(path)) ?? throw new ArgumentException("不支持的文件类型。");

    private async void ManageItem(object sender, RoutedEventArgs e)
    {
        if (_folder == null || _menuTarget?.Tag is not Entry item || IsBin(item.Path)) return;
        string action = (string)((MenuItem)sender).Tag;
        string root = _folder;
        string name = Path.GetFileName(item.Path);
        string directory = root;
        if (action == "删除")
        {
            if (MessageBox.Show(this, $"将「{name}」{(item.IsFolder ? "及全部内容" : "")}移入 {BinName}？\n可在回收站中右键选择“移动到…”恢复。",
                "移入资料回收站", MessageBoxButton.OKCancel, MessageBoxImage.Question, MessageBoxResult.Cancel) != MessageBoxResult.OK) return;
        }
        else
        {
            var picker = new OpenFolderDialog { Title = action + "到当前资料夹内" + (action == "复制" ? "（仅复制已保存内容）" : ""), InitialDirectory = root };
            if (picker.ShowDialog(this) != true) return;
            directory = picker.FolderName;
        }
        if (_folder != root) return;
        try
        {
            CancelCreation();
            if (action == "复制")
            {
                string target = CheckTarget(item.Path, item.IsFolder, directory, name);
                IsEnabled = false;
                try { await Task.Run(() => CopyEntry(item.Path, target, item.IsFolder)); }
                finally { IsEnabled = true; }
            }
            else ChangeEntry(item.Path, item.IsFolder, directory, name, action);
            if (_folder == root) await ReadFolderAsync(root);
        }
        catch (Exception ex) { ShowOperationError(action + " " + name, ex); }
    }

    private void CheckSource(string source, bool folder)
    {
        if (_folder == null || IsBin(source) || Same(source, _folder) || !Within(source, _folder))
            throw new IOException("请选择当前资料夹内的项目。");
        for (string? p = source; p != null && !Same(p, _folder); p = Path.GetDirectoryName(p))
        {
            var attributes = File.GetAttributes(p);
            if (attributes.HasFlag(FileAttributes.ReparsePoint) ||
                (p == source && attributes.HasFlag(FileAttributes.Directory) != folder))
                throw new IOException("项目已变化或包含链接，请刷新。");
        }
    }

    internal string CheckTarget(string source, bool folder, string directory, string name)
    {
        CheckSource(source, folder);
        if (!Within(directory, _folder!) && !Same(directory, Path.TrimEndingDirectorySeparator(_folder!)))
            throw new IOException("请选择当前资料夹内的目标目录。");
        if (folder && Within(directory, source)) throw new IOException("不能放入自身或子目录。");
        string target = AvailablePath(directory, name, Kind(folder, source));
        foreach (var tab in _viewModel.Navigation.OpenPages)
            if (_viewModel.PageManager.TryGetState(tab.PageId, out var state) && state?.Path is { Length: > 0 } path && Within(path, target))
                throw new IOException("目标路径已有打开的标签。");
        return target;
    }

    internal void ChangeEntry(string source, bool folder, string directory, string name, string action)
    {
        if (_viewModel.Navigation.IsChangingPages) throw new IOException("正在打开或关闭标签，请稍后重试。");
        CheckSource(source, folder);
        var pages = _viewModel.PageManager;
        var affected = _viewModel.Navigation.OpenPages.Where(tab =>
            pages.TryGetState(tab.PageId, out var state) && state?.Path is { Length: > 0 } p &&
            (folder ? Within(p, source) : Same(p, source))).ToArray();
        if (action == "删除")
        {
            if (affected.Length > 0) throw new IOException("请先关闭此项目及子目录中打开的标签。");
            directory = Path.Combine(_folder!, BinName);
            if (Within(source, directory)) throw new IOException("项目已在回收站内。");
            Directory.CreateDirectory(directory);
        }
        string destination = CheckTarget(source, folder, directory, name);
        var updates = new List<Action>();
        foreach (var tab in affected)
        {
            if (!pages.TryGetState(tab.PageId, out var state) || state == null ||
                !pages.TryGetController(tab.PageId, out var page) || page is not (TextPageController or CanvasPageController))
                throw new IOException("无法同步标签，请先关闭相关页面。");
            string path = folder ? Path.Combine(destination, Path.GetRelativePath(source, state.Path)) : destination;
            updates.Add(() =>
            {
                if (page is TextPageController text) text.Relocate(path);
                else ((CanvasPageController)page).Relocate(path);
                tab.Title = page is TextPageController ? Path.GetFileName(path) : Path.GetFileNameWithoutExtension(path);
            });
        }
        if (folder) Directory.Move(source, destination);
        else File.Move(source, destination);
        foreach (var update in updates) update();
        ResetResults();
        Query.Clear();
        if (!folder && !source.EndsWith(CanvasFile.Extension, StringComparison.OrdinalIgnoreCase)) return;
        try
        {
            ResourceManager.Shared.Store.RelocateCanvases(source, destination, folder);
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, $"文件或目录已移动到 {destination}。\n图片引用可能仍显示旧路径。" +
                $"请在索引恢复可用后重新打开受影响的画布。\n\n{ex.Message}",
                "资源索引未同步", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

    internal static void CopyEntry(string source, string destination, bool folder)
    {
        // 先在目标目录内完成副本，最后一次移动才使用正式名称。
        string stage = Path.Combine(Path.GetDirectoryName(destination)!, ".cc-copy-" + Guid.NewGuid().ToString("N"));
        try
        {
            if (folder) CopyFolder(source, stage);
            else CopyFile(source, stage);
            if (folder) Directory.Move(stage, destination);
            else File.Move(stage, destination);
        }
        catch
        {
            if (Directory.Exists(stage)) Directory.Delete(stage, true);
            else if (File.Exists(stage)) File.Delete(stage);
            throw;
        }
    }

    private static void CopyFile(string source, string destination)
    {
        if (WorkspaceNames.FileKind(Path.GetExtension(source)) == EntryKind.Canvas)
            CanvasFile.Copy(source, destination);
        else File.Copy(source, destination);
    }

    private static void CopyFolder(string source, string destination)
    {
        Directory.CreateDirectory(destination);
        foreach (var item in new DirectoryInfo(source).EnumerateFileSystemInfos())
        {
            if (item.Attributes.HasFlag(FileAttributes.ReparsePoint))
                throw new IOException("文件夹包含链接，已取消复制。");
            string child = Path.Combine(destination, item.Name);
            if (item is DirectoryInfo) CopyFolder(item.FullName, child);
            else CopyFile(item.FullName, child);
        }
    }
}
