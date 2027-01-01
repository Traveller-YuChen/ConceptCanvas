using ConceptCanvas.ResourceImport;
using static ConceptCanvas.ResourceManagement.ResourcePaths;
using System.IO;

namespace ConceptCanvas.ResourceManagement;

internal sealed partial class ResourceManager
{
    internal event Action<Guid>? Replaced;

    internal Task<ImportBatch> CopyOriginalsAsync(string project, (string Folder, Guid? Id)[] selection,
        string destination, Func<ImportConflict, Decision> ask) =>
        ImportBatchAsync(new([], null, destination, false, BrowserPreferences.Current), ask, CancellationToken.None,
            prepared: () => ResolveOriginals(project, selection, destination));

    private List<ImportItem> ResolveOriginals(string project, (string Folder, Guid? Id)[] selection, string destination)
    {
        var all = Store.ListImages(project);
        var items = new List<ImportItem>();
        foreach (var (source, imageId) in selection)
        {
            bool Subtree(string path) => path == source || path.StartsWith(source + "/", StringComparison.OrdinalIgnoreCase);
            if (imageId == null && Store.ListDocuments(project).Any(d => Subtree(d.Folder!)))
                throw new IOException("暂不支持将含文档的项目子库复制为全局副本。");
            string Folder(string path) => source.Split('/')[^1] + path[source.Length..];
            var images = all.Where(i => imageId == null ? Subtree(i.Folder) :
                i.Id == imageId && i.Folder == source).ToArray();
            if (imageId != null && images.Length == 0) throw new IOException("原引用已失效。");
            if (imageId == null)
            {
                var paths = Store.Folders(project).Where(Subtree).OrderBy(p => p.Length).ToArray();
                if (paths.Length == 0) throw new IOException("原目录已失效。");
                foreach (var path in paths)
                {
                    string folder = Join(destination, Folder(path));
                    Store.CreateFolder(null, Path.GetDirectoryName(folder)!.Replace('\\', '/'), Path.GetFileName(folder));
                }
            }
            foreach (var image in images)
                items.Add(new(LibraryRoot.ImageFile(Root, image.RelativePath), imageId == null ? Folder(image.Folder) : "",
                    OriginalName: (image with { Alias = "" }).Caption));
        }
        return items;
    }

    internal Task<ImportBatch> ImportBatchAsync(ImportPlan plan, Func<ImportConflict, Decision> ask,
        CancellationToken token, Action<string>? progress = null, Func<List<ImportItem>>? prepared = null,
        Func<string,FolderChoice?>? folderPrompt = null, ManualResetEventSlim? pause = null,
        Action<int,int,long>? count = null, ImportItem[]? retryItems = null) => Task.Run(() =>
    {
        lock (_importGate)
        {
            var now = DateTime.Now;
            string targetLabel = plan.Project == null
                ? plan.Automatic ? "自动定向或待整理" : FromStorage(plan.Folder)
                : plan.Project + " / " + plan.Folder;
            string sourceLabel = plan.Paths.Length == 0 ? "" : Path.GetFileName(plan.Paths[0]) +
                (plan.Paths.Length > 1 ? $" 等 {plan.Paths.Length} 项" : "") + " → ";
            var batch = new ImportBatch(Guid.NewGuid().ToString("N"), now.ToString("yyyy-MM-dd HH:mm:ss", System.Globalization.CultureInfo.InvariantCulture),
                sourceLabel + targetLabel);
            var staging = plan.Storage ?? FormattableString.Invariant($"images/Uncheck/{now:yyyyMMdd-HHmmss}-{batch.Id[..10]}");
            if (prepared != null) batch.Items.AddRange(prepared());
            else new ImportPlanner(Root,Store.Folders).Prepare(plan,batch,staging,retryItems,folderPrompt,token);
            Store.BeginImport(batch);
            long bytes=0;
            foreach (var candidate in batch.Items.Where(i => i.Result=="未执行" && !i.EmptyFolder))
            {
                try { bytes += new FileInfo(candidate.Source).Length; }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
            }
            var before = plan.Project == null ? null : Store.ProjectSnapshot(plan.Project);
            var folders = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            FileImporter? files = null;
            var images = new ImageImporter(this);
            var changedLinks = new HashSet<(string Folder,string Id)>();
            var decisions = new Dictionary<string, Decision>();
            var global = Store.ListImages();
            var scope = plan.Project == null ? global : Store.ListImages(plan.Project);
            bool cancelled = batch.State == "已取消", changed = false;
            for (int i = 0; !cancelled && i < batch.Items.Count; i++)
            {
                if (token.IsCancellationRequested) { cancelled = true; break; }
                var item = batch.Items[i];
                if (item.Result != "未执行") continue;
                progress?.Invoke($"{i + 1} / {batch.Items.Count}    {Path.GetFileName(item.Source)}");
                try
                {
                    pause?.Wait(token);
                    count?.Invoke(i,batch.Items.Count,bytes);
                    string target = item.Destination ?? (plan.Project == null ? plan.Folder : staging);
                    bool pending = LibraryRoot.Reserved(target);
                    if (pending && !plan.Automatic && (plan.Project == null || plan.Storage != null)) throw new IOException("禁止主动导入待整理。");
                    var current = plan with { Folder=plan.Project == null ? target : plan.Folder,
                        Storage=plan.Project == null || pending ? null : target };
                    string parent = Join(target,item.Folder);
                    if (prepared == null)
                    {
                        if (Path.GetFullPath(item.Source).StartsWith(Root + Path.DirectorySeparatorChar,StringComparison.OrdinalIgnoreCase))
                            throw new IOException("库内文件请使用资源管理器复制。");
                        if (item.EmptyFolder)
                        {
                            if (!Directory.Exists(item.Source)) throw new IOException("源目录不存在。");
                            LibraryRoot.RejectLink(item.Source);
                        }
                        else
                        {
                            LibraryRoot.RejectLink(item.Source);
                            if (!File.Exists(item.Source)) throw new IOException("源文件不存在。");
                        }
                        if (!pending && LibraryRoot.Reserved(parent))
                            throw new IOException("不能用同名目录导入系统待整理区。");
                        Store.EnsureImportFolder(parent,folders,batch);
                    }
                    if (item.EmptyFolder)
                    {
                        if (plan.Project != null) Store.ImportEmptyProjectFolder(plan.Project,Join(plan.Folder,item.Folder));
                        batch.Items[i] = item with {Result="导入",Detail=parent};
                        Store.SaveImport(batch,i);
                        changed = true;
                    }
                    else if (!Supports(item.Source))
                        (files ??= new FileImporter(Root,Store,plan.Project)).Import(current,batch,i,target,decisions,ask,token,pause);
                    else images.Import(current, batch, i, target, global, scope, decisions, ask, token);
                    changed |= batch.Items[i].Resource != "";
                    if (plan.Project != null && batch.Items[i].Resource != "")
                    {
                        var dest = Join(plan.Folder,item.Folder);
                        changedLinks.Add((dest,batch.Items[i].Resource));
                        if (batch.Items[i].PreviousId is {} previous) changedLinks.Add((dest,previous));
                    }
                }
                catch (OperationCanceledException)
                {
                    batch.Items[i] = item;
                    cancelled = true;
                    break;
                }
                catch (Exception ex)
                {
                    batch.Items[i] = item with { Result = "失败", Detail = ex.Message };
                    Store.SaveImport(batch, i);
                }
            }
            count?.Invoke(batch.Items.Count(i=>i.Result!="未执行"),batch.Items.Count,bytes);
            if (before != null)
            {
                var after = Store.ProjectSnapshot(plan.Project);
                // A background import must not undo unrelated edits made while a prompt was open.
                bool Related(ResourceStore.ProjectRow row) => row.Table == "folder"
                    ? batch.Items.Any(i => i.Result is "导入" or "替换" or "复用" &&
                        (Join(plan.Folder,i.Folder)+"/").StartsWith(row.Folder+"/",StringComparison.OrdinalIgnoreCase))
                    : changedLinks.Contains((row.Folder,row.Id));
                if (Store.ProjectChange(before.Where(Related).ToHashSet(),after.Where(Related).ToHashSet()) is {} links)
                    batch.Changes.Add(links);
            }
            batch.State = cancelled || token.IsCancellationRequested ? "已取消" :
                batch.Items.Any(i => i.Result == "失败") ? (changed ? "部分失败" : "失败") : "完成";
            Store.SaveImport(batch, -1);
            Store.NotifyImport(batch);
            if (changed && plan.Project != null && plan.Storage == null && !cancelled)
                TryOrganize(token);
            if (changed) ImagesChanged?.Invoke();
            return batch;
        }
    });
}
