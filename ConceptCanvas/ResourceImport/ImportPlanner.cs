using ConceptCanvas.ResourceManagement;
using System.IO;
using static ConceptCanvas.ResourceManagement.ResourcePaths;

namespace ConceptCanvas.ResourceImport;

// Discover sources and map destinations before the first database or file write.
internal sealed class ImportPlanner(string root, Func<string?,string[]> listFolders)
{
    internal void Prepare(ImportPlan plan, ImportBatch batch, string staging, ImportItem[]? retryItems,
        Func<string,FolderChoice?>? folderPrompt, CancellationToken token)
    {
        var conflicts = new FolderConflictResolver(listFolders);
        batch.Items.AddRange(retryItems ?? Expand(plan, token).ToArray());
        var groups = BrowserPreferences.Groups(plan.Settings.Types);
        var routes = plan.Settings.Destinations();
        string Type(string path) => groups.FirstOrDefault(g =>
            g.Value.Contains(Path.GetExtension(path).TrimStart('.'),StringComparer.OrdinalIgnoreCase)).Key ?? "其他";
        string Route(string source)
        {
            if (!routes.TryGetValue(Type(source),out var route)) return staging;
            try { return Directory.Exists(LibraryRoot.Managed(root,route)) ? route : staging; }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return staging; }
        }
        // Use one destination per selected tree even when some files have different routes.
        var treeRoutes = plan.Automatic ? batch.Items.Where(i=>i.Folder!="" && !i.EmptyFolder && i.Result=="未执行")
            .GroupBy(i=>i.Folder.Split('/')[0],StringComparer.OrdinalIgnoreCase)
            .ToDictionary(g=>g.Key,g=>g.Select(i=>Route(i.Source)).Distinct(StringComparer.OrdinalIgnoreCase).Take(2).ToArray(),
                StringComparer.OrdinalIgnoreCase) : null;
        string Destination(ImportItem item)
        {
            if (item.Destination != null)
            {
                if (plan.Automatic && !LibraryRoot.Reserved(item.Destination) &&
                    !Directory.Exists(LibraryRoot.Managed(root,item.Destination))) return staging;
                return item.Destination;
            }
            if (!plan.Automatic) return plan.Project == null ? plan.Folder : plan.Storage ?? staging;
            if (item.Folder.Length == 0) return Route(item.Source);
            return treeRoutes!.TryGetValue(item.Folder.Split('/')[0],out var options) && options.Length == 1
                ? options[0] : staging;
        }
        for (int i=0; i<batch.Items.Count; i++)
        {
            var item = batch.Items[i];
            if (item.Result != "未执行") continue;
            if (!item.EmptyFolder && plan.Types is { Length: >0 } && !plan.Types.Contains(Type(item.Source)))
                batch.Items[i] = item with { Result="跳过", Detail="类型筛选" };
            else batch.Items[i] = item with { Destination=Destination(item) };
        }
        if (retryItems == null && !plan.Flatten && batch.Items.Any(i => i.Folder.Length > 0))
        {
            try
            {
                if (!plan.Automatic) conflicts.Resolve(plan,batch.Items,folderPrompt,token);
                else
                {
                    var groupsByTarget = batch.Items.Select((item,index)=>(item,index)).Where(x=>x.item.Folder!="")
                        .GroupBy(x=>x.item.Destination ?? staging).ToArray();
                    foreach (var group in groupsByTarget)
                    {
                        var treePlan = plan with { Folder=plan.Project == null ? group.Key : plan.Folder,
                            Storage=plan.Project == null || group.Key == staging ? null : group.Key };
                        var rows = group.Select(x=>x.item).ToList();
                        conflicts.Resolve(treePlan,rows,folderPrompt,token);
                        int offset=0;
                        foreach (var pair in group) batch.Items[pair.index]=rows[offset++];
                    }
                }
            }
            catch (OperationCanceledException) { batch.State = "已取消"; }
        }
        if (batch.Items.Count > 0)
            batch.Items[0] = batch.Items[0] with { RetryData = System.Text.Json.JsonSerializer.Serialize(plan with {
                Paths=[], OnName=null, OnDuplicate=null, Settings=plan.Settings with { RecentPaths=null,PinOrder=null,HiddenDefaults=null }
            }) };
    }

    private IEnumerable<ImportItem> Expand(ImportPlan plan, CancellationToken token)
    {
        foreach (string path in plan.Paths)
        {
            if (token.IsCancellationRequested) yield break;
            if (Path.GetFullPath(path).StartsWith(Path.TrimEndingDirectorySeparator(root) + Path.DirectorySeparatorChar,StringComparison.OrdinalIgnoreCase))
            {
                yield return new(path,"","跳过","库内文件请使用资源管理器复制。");
                continue;
            }
            if (!Directory.Exists(path)) { yield return new(path, ""); continue; }
            var pending = new Stack<string>();
            pending.Push(path);
            while (pending.TryPop(out var directory))
            {
                if (token.IsCancellationRequested) yield break;
                if (Path.TrimEndingDirectorySeparator(directory).Equals(root, StringComparison.OrdinalIgnoreCase))
                {
                    yield return new(directory, "", "跳过", "跳过资源库本身。");
                    continue;
                }
                string[] children = [];
                string? error = null;
                try
                {
                    if (File.GetAttributes(directory).HasFlag(FileAttributes.ReparsePoint))
                        throw new IOException("不跟随目录链接。");
                    children = Directory.GetFileSystemEntries(directory);
                    Array.Sort(children, StringComparer.OrdinalIgnoreCase);
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { error = ex.Message; }
                if (error != null) { yield return new(directory, "", "失败", error); continue; }
                string folder = Path.GetRelativePath(Path.GetDirectoryName(path) ?? path, directory).Replace('\\','/');
                if (children.Length == 0 && !plan.Flatten && folder != ".")
                    yield return new(directory,folder,EmptyFolder:true);
                foreach (var child in children)
                {
                    if (token.IsCancellationRequested) yield break;
                    if (Directory.Exists(child))
                    {
                        if (!plan.TopOnly) pending.Push(child);
                        else yield return new(child,"","跳过","仅导入当前层级");
                        continue;
                    }
                    yield return new(child, plan.Flatten || folder == "." ? "" : folder);
                }
            }
        }
    }
}
