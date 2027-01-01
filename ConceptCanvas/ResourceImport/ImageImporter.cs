using ConceptCanvas.ResourceManagement;
using System.IO;
using static ConceptCanvas.ResourceManagement.ResourcePaths;

namespace ConceptCanvas.ResourceImport;

internal sealed class ImageImporter(ResourceManager manager)
{
    internal void Import(ImportPlan plan, ImportBatch batch, int index, string staging, List<ImageResource> global,
        List<ImageResource> scope, Dictionary<string, Decision> decisions, Func<ImportConflict, Decision> ask, CancellationToken token)
    {
        var item = batch.Items[index];
        if (!ResourceManager.Supports(item.Source) || File.GetAttributes(item.Source).HasFlag(FileAttributes.ReparsePoint))
            throw new IOException("仅导入非链接的 PNG、JPEG、BMP 图片。");
        using var input = ResourceManager.OpenImage(item.Source);
        var incoming = ResourceManager.InspectImport(input,item.OriginalName ?? Path.GetFileName(item.Source));
        bool project = plan.Project != null;
        var settings = plan.Settings;
        string folder = Join(plan.Folder, item.Folder);
        string storage = project ? Join(staging, item.Folder) : folder;
        if ((!project && !plan.Automatic || project && plan.Storage != null) && LibraryRoot.Reserved(storage))
            throw new IOException("待整理目录仅供自动暂存，请选择其他目录。");
        string name = incoming.Name;
        LibraryRoot.ValidateName(name);
        var candidates = scope.Where(r =>
        {
            string path = project ? r.Folder : Path.GetDirectoryName(r.RelativePath)!.Replace('\\','/');
            return path.Equals(folder, StringComparison.OrdinalIgnoreCase);
        }).ToList();
        var duplicates = global.Where(r => r.Checksum == incoming.Checksum).ToList();
        ImageResource? match = settings.DuplicateMode == 3 ? null : duplicates.FirstOrDefault();
        ImageResource? reuse = null, replacing = null;
        bool SameName(ImageResource r) => r.Caption.Equals(name, StringComparison.OrdinalIgnoreCase);
        string storageName = incoming.Name;
        bool CanLink(ImageResource r) => !project || !scope.Any(s => s.Id == r.Id && s.Folder == folder);
        Decision Resolve(string kind, ImageResource old, bool canReuse, bool canReplace)
        {
            string suggested = kind == "全局同名" ? storageName : name;
            var names = kind == "全局同名" ? global : candidates;
            for (int n = 2; names.Any(c => c.Caption.Equals(suggested, StringComparison.OrdinalIgnoreCase)); n++)
                suggested = $"{Path.GetFileNameWithoutExtension(name)} ({n}){Path.GetExtension(name)}";
            string key = $"{kind}/{canReuse}/{canReplace}";
            if (decisions.TryGetValue(key, out var preset)) return preset with { Name = suggested };
            var rule = kind == "内容重复" ? plan.OnDuplicate : plan.OnName;
            if (rule == ImportChoice.Rename || rule == ImportChoice.Skip ||
                rule == ImportChoice.Replace && canReplace || rule == ImportChoice.Reuse && canReuse ||
                rule == ImportChoice.Keep && kind == "内容重复") return new(rule.Value,suggested);
            var response = ask(new(kind, item.Source, incoming with { Name = kind == "全局同名" ? storageName : name }, old, manager.Store.Describe(old),
                suggested, project, canReuse, canReplace));
            if (response.Repeat && response.Choice != ImportChoice.Cancel) decisions[key] = response;
            return response;
        }
        void Skip(string reason)
        {
            batch.Items[index] = item with { Result = "跳过", Detail = reason, Hash = incoming.Checksum, Match = match?.Id.ToString("N") ?? "" };
            manager.Store.SaveImport(batch, index);
        }

        while (candidates.FirstOrDefault(SameName) is { } existing)
        {
            bool here = project ? existing.Folder == folder :
                Path.GetDirectoryName(existing.RelativePath)!.Replace('\\','/') == folder;
            bool equal = existing.Checksum == incoming.Checksum;
            var decision = Resolve("同名", existing, equal, here && !equal && candidates.Count(SameName) == 1);
            if (decision.Choice == ImportChoice.Cancel) throw new OperationCanceledException();
            if (decision.Choice == ImportChoice.Rename)
            {
                if (decision.Name.Trim().Equals(name,StringComparison.OrdinalIgnoreCase)) throw new IOException("新名称与原名称相同。");
                name = decision.Name.Trim();
                LibraryRoot.ValidateName(name);
                if (!Path.GetExtension(name).Equals(Path.GetExtension(incoming.Name), StringComparison.OrdinalIgnoreCase))
                    throw new IOException("请保留原扩展名。");
                continue;
            }
            if (decision.Choice == ImportChoice.Reuse && equal)
            {
                manager.VerifyExisting(existing);
                batch.Items[index] = item with { Result = "复用", Detail = existing.Caption + " · " + existing.RelativePath,
                    Resource = existing.Id.ToString("N"), Hash = incoming.Checksum, Match = existing.Id.ToString("N") };
                manager.Store.SaveImport(batch, index);
                return;
            }
            if (decision.Choice != ImportChoice.Replace || !here || equal || candidates.Count(SameName) != 1)
            { Skip("同名冲突"); return; }
            replacing = existing;
            break;
        }

        // A project destination may point to an already populated physical folder.
        // Never replace a global file while resolving a virtual conflict.
        storageName = name;
        if (project && plan.Storage != null)
        {
            var physical = global.Where(r =>
            {
                string dir = Path.GetDirectoryName(r.RelativePath)!.Replace('\\','/');
                return dir.Equals(storage, StringComparison.OrdinalIgnoreCase);
            }).ToList();
            while (reuse == null && physical.FirstOrDefault(i =>
                i.Caption.Equals(storageName, StringComparison.OrdinalIgnoreCase)) is { } taken)
            {
                bool canUse = taken.Checksum == incoming.Checksum && CanLink(taken);
                var answer = Resolve("全局同名", taken, canUse, false);
                if (answer.Choice == ImportChoice.Cancel) throw new OperationCanceledException();
                if (answer.Choice == ImportChoice.Reuse && canUse) { reuse = taken; break; }
                if (answer.Choice != ImportChoice.Rename) { Skip("全局同名"); return; }
                if (answer.Name.Trim().Equals(storageName,StringComparison.OrdinalIgnoreCase)) throw new IOException("请使用不同的全局名称。");
                storageName = answer.Name.Trim();
                LibraryRoot.ValidateName(storageName);
                if (!Path.GetExtension(storageName).Equals(Path.GetExtension(incoming.Name), StringComparison.OrdinalIgnoreCase))
                    throw new IOException("请保留原扩展名。");
            }
        }
        if (reuse == null && match != null && (project || replacing == null))
        {
            if (settings.DuplicateMode == 1 || plan.OnDuplicate != null)
            {
                var decision = Resolve("内容重复", match, project && CanLink(match), false);
                if (decision.Choice == ImportChoice.Cancel) throw new OperationCanceledException();
                if (decision.Choice == ImportChoice.Skip) { Skip("重复文件"); return; }
                if (project && decision.Choice == ImportChoice.Reuse && CanLink(match)) reuse = match;
            }
            if (project && plan.OnDuplicate == null && settings.DuplicateMode == 2 && duplicates.Count == 1 && CanLink(match)) reuse = match;
        }
        token.ThrowIfCancellationRequested();
        if (reuse != null) manager.VerifyExisting(reuse);
        if (replacing != null && !project) manager.VerifyExisting(replacing);
        Guid id = !project && replacing != null ? replacing.Id : incoming.Id;
        var image = reuse ?? incoming with
        {
            Name = storageName, Id = id,
            RelativePath = Path.Combine(storage.Replace('/', Path.DirectorySeparatorChar), $"{id:N}-{incoming.Checksum}{incoming.Extension}")
        };
        batch.Items[index] = item with
        {
            Result = replacing != null ? "替换" : reuse == null ? "导入" : "复用", PreviousId=replacing?.Id.ToString("N"),
            Detail = $"{folder}/{name} · {image.RelativePath}", Hash = incoming.Checksum,
            Resource = image.Id.ToString("N"), Match = match?.Id.ToString("N") ?? "", MatchPath = match?.RelativePath ?? ""
        };
        manager.Store.CommitImport(batch, index, input, image, reuse != null, replacing, plan.Project, folder,
            image.Name == name ? "" : name, LibraryRoot.Reserved(storage));
        if (replacing != null)
        {
            scope.Remove(replacing);
            if (!project)
            {
                manager.InvalidateImage(id);
            }
        }
        if (reuse == null)
        {
            global.Add(image);
            if (item.Destination != null)
                batch.Changes.Add(manager.Store.ImportImageChange(image,project ? null : replacing,batch.Id));
        }
        if (project) scope.Add(image with { Folder = folder, Alias = image.Name == name ? "" : name });
    }
}
