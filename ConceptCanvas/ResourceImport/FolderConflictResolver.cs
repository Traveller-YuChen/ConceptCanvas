using ConceptCanvas.ResourceManagement;
using System.IO;
using static ConceptCanvas.ResourceManagement.ResourcePaths;

namespace ConceptCanvas.ResourceImport;

internal sealed class FolderConflictResolver(Func<string?,string[]> listFolders)
{
    // Bind each source directory once, including descendants of a renamed parent.
    internal void Resolve(ImportPlan plan, List<ImportItem> items,
        Func<string,FolderChoice?>? prompt, CancellationToken token)
    {
        var comparer = StringComparer.OrdinalIgnoreCase;
        var folders = listFolders(plan.Project).ToHashSet(comparer);
        var physical = plan.Project != null && plan.Storage != null ? listFolders(null).ToHashSet(comparer) : null;
        var mapped = new Dictionary<string,string?>(comparer);
        bool Exists(string path) => folders.Contains(Join(plan.Folder,path)) ||
            physical?.Contains(Join(plan.Storage!,path)) == true;

        for (int i = 0; i < items.Count; i++)
        {
            token.ThrowIfCancellationRequested();
            var item = items[i];
            if (item.Result != "未执行" || item.Folder == "") continue;
            var parts = item.Folder.Split('/');
            string source = item.EmptyFolder ? item.Source : Path.GetDirectoryName(item.Source)!;
            for (int n = 1; n < parts.Length; n++) source = Path.GetDirectoryName(source)!;
            string parent = "";
            for (int n = 0; n < parts.Length; n++)
            {
                string name = parts[n];
                if (n > 0) source = Path.Combine(source,name);
                if (!mapped.TryGetValue(source,out var next))
                {
                    next = Join(parent,name);
                    if (Exists(next))
                    {
                        var action = plan.Settings.SilentFolderChoice;
                        if (plan.Settings.PromptFolderConflict)
                        {
                            string target = plan.Project == null ? FromStorage(Join(plan.Folder,next))
                                : "项目资源库/" + Join(plan.Folder,next) +
                                  (physical == null ? "" : "\n" + FromStorage(Join(plan.Storage!,next)));
                            action = prompt?.Invoke(source + "\n→ " + target) ?? throw new OperationCanceledException();
                        }
                        if (action == FolderChoice.Skip) next = null;
                        else if (action == FolderChoice.Rename)
                            for (int k = 2; Exists(next); k++) next = Join(parent,$"{name} ({k})");
                    }
                    mapped.Add(source,next);
                    if (next != null)
                    {
                        folders.Add(Join(plan.Folder,next));
                        physical?.Add(Join(plan.Storage!,next));
                    }
                }
                if (next == null)
                {
                    items[i] = item with { Result = "跳过", Detail = "跳过同名目录及其下级内容：" + source };
                    break;
                }
                parent = next;
                if (n == parts.Length-1) items[i] = item with { Folder = parent };
            }
        }
    }
}
