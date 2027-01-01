using System.IO;
using System.Windows;

namespace ConceptCanvas.ResourceManagement;

public partial class ResourcePageView
{
    private async void OpenDocument(ResourceStore.Document doc)
    {
        try
        {
            string file = ResourceManager.Shared.Store.ResolveDocument(doc);
            if (_shell != null && Path.GetExtension(file).ToLowerInvariant() is (".md" or ".txt"))
                await _shell.OpenTextFileAsync(file);
            else OpenExternal(file,false,false);
        }
        catch (Exception ex) { Status.Text = ex.Message; }
    }

    private void OpenExternal(string file,bool choose,bool reveal)
    {
        if (!File.Exists(file)) throw new IOException("文件已移动或不存在。");
        LibraryRoot.RejectLink(file);
        if (!reveal && Path.GetExtension(file).ToLowerInvariant() is not
            (".md" or ".txt" or ".png" or ".jpg" or ".jpeg" or ".bmp" or ".gif" or ".webp" or ".pdf" or ".mp3" or ".mp4" or ".wav" or ".flac" or ".mkv" or ".zip"))
        {
            if (MessageBox.Show(Window.GetWindow(this),
                $"即将通过系统打开此文件，程序、脚本和快捷方式可能执行代码。请确认来源可信。\n\n{file}",
                "确认打开",MessageBoxButton.YesNo,MessageBoxImage.Warning,MessageBoxResult.No) != MessageBoxResult.Yes) return;
        }
        var start = reveal ? new System.Diagnostics.ProcessStartInfo(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows),"explorer.exe"),$"/select,\"{file}\"")
            : choose ? new System.Diagnostics.ProcessStartInfo(Path.Combine(Environment.SystemDirectory,"rundll32.exe"),$"shell32.dll,OpenAs_RunDLL \"{file}\"")
            : new System.Diagnostics.ProcessStartInfo(file) { UseShellExecute = true };
        System.Diagnostics.Process.Start(start)?.Dispose();
    }

    private void ShowFile(Entry entry,bool reveal)
    {
        try
        {
            var manager = ResourceManager.Shared;
            string file = entry.Text is {} doc ? manager.Store.ResolveDocument(doc) :
                LibraryRoot.ImageFile(manager.Root,entry.Image!.RelativePath);
            OpenExternal(file,!reveal,reveal);
        }
        catch (Exception ex) { Status.Text = ex.Message; }
    }

    private void RequireClosed(IEnumerable<ResourceStore.Document> docs)
    {
        if (_shell == null) return;
        var paths = docs.Select(d => LibraryRoot.Managed(ResourceManager.Shared.Root,d.Relative)).ToHashSet(StringComparer.OrdinalIgnoreCase);
        if (_shell.TabManager.Tabs.Any(tab => _shell.PageManager.TryGetState(tab.PageId,out var state) &&
            state?.Path != null && paths.Contains(state.Path)))
            throw new IOException("请先保存并关闭相关文本标签页。");
    }

    private bool ConfirmRemoval(string message) => MessageBox.Show(Window.GetWindow(this),message,
        "确认删除",MessageBoxButton.YesNo,MessageBoxImage.Warning,MessageBoxResult.No) == MessageBoxResult.Yes;

    private async void DeleteText(Entry entry)
    {
        if (_busy || entry.Text == null) return;
        _busy = true;
        try
        {
            var project = Virtual(entry.Path) ? _project ?? throw new IOException("项目已关闭。") : null;
            if (project == null) RequireClosed([entry.Text]);
            if (!ConfirmRemoval(project == null ? $"将「{entry.Label}」移入回收站？项目引用将暂时不可用。" :
                $"移除「{entry.Label}」的项目引用？全局原件将保留。")) return;
            var store = ResourceManager.Shared.Store;
            if (project != null) await ProjectEdit("移除文档引用",project,() => store.RemoveDocument(entry.Text,project));
            else
            {
                await Task.Run(() => store.RemoveDocument(entry.Text,null));
                Record("删除文档",store.ArchiveChange(false,[],text:entry.Text));
            }
            await ReloadAsync();
        }
        catch (Exception ex) { Status.Text = ex.Message; }
        finally { _busy = false; }
    }

    private async void DeleteFolder(Entry entry)
    {
        if (_busy || !entry.Folder || !Mutable(entry)) return;
        _busy = true;
        try
        {
            var project = Virtual(entry.Path) ? _project ?? throw new IOException("项目已关闭。") : null;
            var manager = ResourceManager.Shared;
            var plan = await Task.Run(() => manager.Store.InspectFolder(project,Relative(entry.Path)));
            if (!IsLoaded || project != null && _project != project) return;
            int children = plan.Paths.Length-1;
            if (project != null)
            {
                if (!ConfirmRemoval($"删除「{entry.Path}」和下级 {children} 个子库？\n将移除 {plan.Links.Length+plan.Texts.Length} 处项目引用及其附加信息。全局文件和画布保留。")) return;
                await ProjectEdit("删除项目子库",project,() => manager.Store.RemoveProjectFolder(plan));
            }
            else
            {
                RequireClosed(plan.Texts);
                int refs = plan.Images.Sum(i => i.References.Length);
                if (!ConfirmRemoval($"删除「{entry.Path}」和下级 {children} 个子库？\n{plan.Images.Length} 张图片和 {plan.Texts.Length} 个其他文件将进入回收站，空目录不会保留。\n已登记图片引用记录 {refs} 条。已有引用在原件还原前可能不可用。")) return;
                if (plan.Images.Any(p => ResourceDrafts.HasPending(p.Image.Id))) throw new IOException("请先保存相关属性草稿。");
                await manager.TrashAsync(plan.Images,plan);
                Record("删除子库",manager.Store.ArchiveChange(false,plan.Images,plan));
            }
            await ReloadAsync(project == null ? "子库已删除，原件可从回收站还原。" : "项目子库已移除，全局文件保留。");
        }
        catch (Exception ex) { Status.Text = ex.Message; }
        finally { _busy = false; }
    }
}
