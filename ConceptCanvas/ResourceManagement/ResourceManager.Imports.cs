using System.IO;

namespace ConceptCanvas.ResourceManagement;

internal sealed record ImportItem(string Source, string Folder, string Result = "未执行", string Detail = "",
    string Hash = "", string Match = "", string Resource = "", string MatchPath = "", string? OriginalName = null);
internal sealed record ImportBatch(string Id, string Created, string Target)
{
    internal List<ImportItem> Items { get; } = [];
    internal string State { get; set; } = "未完成";
    internal string Summary => $"{Created}  ·  {State}  ·  成功 {Items.Count(i => i.Result is "导入" or "替换" or "复用" or "已检查")}" +
        $"  跳过 {Items.Count(i => i.Result == "跳过")}  失败 {Items.Count(i => i.Result == "失败")}" +
        $"  未执行 {Items.Count(i => i.Result == "未执行")}  重复 {Items.Count(i => i.Match != "")} 项 / " +
        $"{Items.Where(i => i.Match != "").Select(i => i.Hash).Distinct().Count()} 组";
    public override string ToString() => Summary;
}

internal enum ImportChoice { Cancel, Skip, Rename, Replace, Reuse, Keep }
internal sealed record Decision(ImportChoice Choice, string Name = "", bool Repeat = false);
internal sealed record ImportConflict(string Kind, string Source, ImageResource Incoming, ImageResource Existing,
    string Comparison, string Suggested, bool Project, bool CanReuse, bool CanReplace);
internal sealed record ImportPlan(string[] Paths, string? Project, string Folder, bool Flatten,
    BrowserPreferences Settings, string? Storage = null);

internal sealed partial class ResourceManager
{
    internal event Action<Guid>? Replaced;

    private IEnumerable<ImportItem> Expand(ImportPlan plan, CancellationToken token)
    {
        foreach (string path in plan.Paths)
        {
            if (token.IsCancellationRequested) yield break;
            if (!Directory.Exists(path)) { yield return new(path, ""); continue; }
            var pending = new Stack<string>();
            pending.Push(path);
            while (pending.TryPop(out var directory))
            {
                if (token.IsCancellationRequested) yield break;
                if (Path.TrimEndingDirectorySeparator(directory).Equals(Root, StringComparison.OrdinalIgnoreCase))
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
                foreach (var child in children)
                {
                    if (token.IsCancellationRequested) yield break;
                    if (Directory.Exists(child)) { pending.Push(child); continue; }
                    if (!Supports(child)) continue;
                    string folder = Path.GetRelativePath(Path.GetDirectoryName(path) ?? path, directory).Replace('\\','/');
                    yield return new(child, plan.Flatten || folder == "." ? "" : folder);
                }
            }
        }
    }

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
        CancellationToken token, Action<string>? progress = null, Func<List<ImportItem>>? prepared = null) => Task.Run(() =>
    {
        lock (_importGate)
        {
            var now = DateTime.Now;
            var batch = new ImportBatch(Guid.NewGuid().ToString("N"), now.ToString("yyyy-MM-dd HH:mm:ss", System.Globalization.CultureInfo.InvariantCulture),
                (plan.Project ?? Root) + " / " + plan.Folder);
            var staging = plan.Storage ?? FormattableString.Invariant($"images/Uncheck/{now:yyyyMMdd-HHmmss}-{batch.Id[..10]}");
            batch.Items.AddRange(prepared?.Invoke() ?? Expand(plan, token));
            Store.BeginImport(batch);
            var decisions = new Dictionary<string, Decision>();
            var global = Store.ListImages();
            var scope = plan.Project == null ? global : Store.ListImages(plan.Project);
            bool cancelled = false, changed = false;
            for (int i = 0; i < batch.Items.Count; i++)
            {
                if (token.IsCancellationRequested) { cancelled = true; break; }
                var item = batch.Items[i];
                if (item.Result != "未执行") continue;
                progress?.Invoke($"{i + 1} / {batch.Items.Count}    {Path.GetFileName(item.Source)}");
                try
                {
                    ImportOne(plan, batch, i, staging, global, scope, decisions, ask, token);
                    changed |= batch.Items[i].Resource != "";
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
            batch.State = cancelled || token.IsCancellationRequested ? "已取消" : "完成";
            Store.SaveImport(batch, -1);
            Store.NotifyImport(batch);
            if (changed && plan.Project != null && plan.Storage == null && !cancelled)
                TryOrganize(token);
            if (changed) ImagesChanged?.Invoke();
            return batch;
        }
    });

    private void ImportOne(ImportPlan plan, ImportBatch batch, int index, string staging, List<ImageResource> global,
        List<ImageResource> scope, Dictionary<string, Decision> decisions, Func<ImportConflict, Decision> ask, CancellationToken token)
    {
        var item = batch.Items[index];
        if (!Supports(item.Source) || File.GetAttributes(item.Source).HasFlag(FileAttributes.ReparsePoint))
            throw new IOException("仅导入非链接的 PNG、JPEG、BMP 图片。");
        using var input = Open(item.Source);
        var incoming = Inspect(input, Guid.NewGuid(), item.OriginalName ?? Path.GetFileName(item.Source));
        Decode(input, incoming, 128);
        bool project = plan.Project != null;
        var settings = plan.Settings;
        bool deep = project ? settings.ProjectDeep : settings.GlobalDeep;
        bool byContent = project ? settings.ProjectContent : settings.GlobalContent;
        string folder = Join(plan.Folder, item.Folder);
        string storage = project ? Join(staging, item.Folder) : folder;
        string name = incoming.Name;
        var candidates = scope.Where(r =>
        {
            string path = project ? r.Folder : Path.GetDirectoryName(r.RelativePath)!.Replace('\\','/');
            return path.Equals(folder, StringComparison.OrdinalIgnoreCase) ||
                deep && (folder.Length == 0 || path.StartsWith(folder + "/", StringComparison.OrdinalIgnoreCase));
        }).ToList();
        var duplicates = global.Where(r => r.Checksum == incoming.Checksum).ToList();
        ImageResource? match = settings.DuplicateMode == 3 ? null : duplicates.FirstOrDefault();
        ImageResource? reuse = null, replacing = null;
        bool SameName(ImageResource r) => r.Caption.Equals(name, StringComparison.OrdinalIgnoreCase);
        string storageName = incoming.Name;
        bool CanLink(ImageResource r) => !project || !scope.Any(s => s.Id == r.Id && s.Folder == folder);
        Decision Resolve(string kind, ImageResource old, bool canReuse, bool canReplace)
        {
            string suggested = name;
            var names = kind == "全局同名" ? global : candidates;
            for (int n = 2; names.Any(c => c.Caption.Equals(suggested, StringComparison.OrdinalIgnoreCase)); n++)
                suggested = $"{Path.GetFileNameWithoutExtension(name)} ({n}){Path.GetExtension(name)}";
            string key = $"{kind}/{canReuse}/{canReplace}";
            if (decisions.TryGetValue(key, out var preset)) return preset with { Name = suggested };
            var response = ask(new(kind, item.Source, incoming with { Name = kind == "全局同名" ? storageName : name }, old, Store.Describe(old),
                suggested, project, canReuse, canReplace));
            if (response.Repeat && response.Choice != ImportChoice.Cancel) decisions[key] = response;
            return response;
        }
        void Skip(string reason)
        {
            batch.Items[index] = item with { Result = "跳过", Detail = reason, Hash = incoming.Checksum, Match = match?.Id.ToString("N") ?? "" };
            Store.SaveImport(batch, index);
        }

        if (byContent && candidates.FirstOrDefault(r => r.Checksum == incoming.Checksum) is { } same)
        {
            var decision = Resolve("内容唯一", same, true, false);
            if (decision.Choice == ImportChoice.Cancel) throw new OperationCanceledException();
            if (decision.Choice != ImportChoice.Reuse) { Skip("内容已存在"); return; }
            VerifyExisting(same);
            batch.Items[index] = item with { Result = "复用", Resource = same.Id.ToString("N"),
                Detail = same.Caption + " · " + same.RelativePath, Hash = incoming.Checksum, Match = same.Id.ToString("N") };
            Store.SaveImport(batch, index);
            return;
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
                name = decision.Name.Trim();
                LibraryRoot.ValidateName(name);
                if (!Path.GetExtension(name).Equals(Path.GetExtension(incoming.Name), StringComparison.OrdinalIgnoreCase))
                    throw new IOException("请保留原扩展名。");
                continue;
            }
            if (decision.Choice == ImportChoice.Reuse && equal)
            {
                VerifyExisting(existing);
                batch.Items[index] = item with { Result = "复用", Detail = existing.Caption + " · " + existing.RelativePath,
                    Resource = existing.Id.ToString("N"), Hash = incoming.Checksum, Match = existing.Id.ToString("N") };
                Store.SaveImport(batch, index);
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
                return dir.Equals(storage, StringComparison.OrdinalIgnoreCase) ||
                    settings.GlobalDeep && dir.StartsWith(storage + "/", StringComparison.OrdinalIgnoreCase);
            }).ToList();
            if (settings.GlobalContent && physical.FirstOrDefault(i => i.Checksum == incoming.Checksum) is { } equalFile)
            {
                var answer = Resolve("内容唯一", equalFile, CanLink(equalFile), false);
                if (answer.Choice == ImportChoice.Cancel) throw new OperationCanceledException();
                if (answer.Choice != ImportChoice.Reuse || !CanLink(equalFile)) { Skip("全局内容唯一"); return; }
                reuse = equalFile;
            }
            while (reuse == null && physical.FirstOrDefault(i =>
                i.Caption.Equals(storageName, StringComparison.OrdinalIgnoreCase)) is { } taken)
            {
                bool canUse = taken.Checksum == incoming.Checksum && CanLink(taken);
                var answer = Resolve("全局同名", taken, canUse, false);
                if (answer.Choice == ImportChoice.Cancel) throw new OperationCanceledException();
                if (answer.Choice == ImportChoice.Reuse && canUse) { reuse = taken; break; }
                if (answer.Choice != ImportChoice.Rename) { Skip("全局同名"); return; }
                storageName = answer.Name.Trim();
                LibraryRoot.ValidateName(storageName);
                if (!Path.GetExtension(storageName).Equals(Path.GetExtension(incoming.Name), StringComparison.OrdinalIgnoreCase))
                    throw new IOException("请保留原扩展名。");
            }
        }
        if (reuse == null && match != null && (project || replacing == null))
        {
            if (settings.DuplicateMode == 1)
            {
                var decision = Resolve("内容重复", match, CanLink(match), false);
                if (decision.Choice == ImportChoice.Cancel) throw new OperationCanceledException();
                if (decision.Choice == ImportChoice.Skip) { Skip("重复文件"); return; }
                if (decision.Choice == ImportChoice.Reuse && CanLink(match)) reuse = match;
            }
            if (settings.DuplicateMode == 2 && duplicates.Count == 1 && CanLink(match)) reuse = match;
        }
        token.ThrowIfCancellationRequested();
        if (reuse != null) VerifyExisting(reuse);
        if (replacing != null && !project) VerifyExisting(replacing);
        Guid id = !project && replacing != null ? replacing.Id : incoming.Id;
        var image = reuse ?? incoming with
        {
            Name = storageName, Id = id,
            RelativePath = Path.Combine(storage.Replace('/', Path.DirectorySeparatorChar), $"{id:N}-{incoming.Checksum}{incoming.Extension}")
        };
        batch.Items[index] = item with
        {
            Result = replacing != null ? "替换" : reuse == null ? "导入" : "复用",
            Detail = $"{folder}/{name} · {image.RelativePath}", Hash = incoming.Checksum,
            Resource = image.Id.ToString("N"), Match = match?.Id.ToString("N") ?? "", MatchPath = match?.RelativePath ?? ""
        };
        Store.CommitImport(batch, index, input, image, reuse != null, replacing, plan.Project, folder,
            image.Name == name ? "" : name, project && plan.Storage == null);
        if (replacing != null)
        {
            scope.Remove(replacing);
            if (!project)
            {
                InvalidateImage(id);
            }
        }
        if (reuse == null) global.Add(image);
        if (project) scope.Add(image with { Folder = folder, Alias = image.Name == name ? "" : name });
    }

    private void VerifyExisting(ImageResource image)
    {
        using var file = Open(LibraryRoot.ImageFile(Root, image.RelativePath));
        if (Digest(file) != image.Checksum) throw new IOException("复用目标校验失败。");
    }

    internal async Task<ImportBatch> ScanAsync(string? project, string folder, CancellationToken token,
        Action<string>? progress = null)
    {
        if (project == null && folder is "" or "images")
        {
            var result = await RunJobAsync(Job.Scan, token, progress);
            return result.Batch ?? throw new IOException(result.Detail);
        }
        return await Task.Run(() =>
        {
            lock (_importGate) return Scan(project, folder, token, progress, "手动");
        });
    }

    private ImportBatch Scan(string? project, string folder, CancellationToken token, Action<string>? progress, string source, int retries = 0, Action? retry = null)
    {
        var batch = new ImportBatch(Guid.NewGuid().ToString("N"), DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss"),
            source + "扫描 · " + (project ?? Root) + " / " + folder);
        var files = Store.ListImages(project).Where(image =>
        {
            string path = project != null ? image.Folder : Path.GetDirectoryName(image.RelativePath)!.Replace('\\','/');
            return folder == "" || path == folder || path.StartsWith(folder + "/", StringComparison.OrdinalIgnoreCase);
        }).DistinctBy(i => i.Id).ToList();
        foreach (var image in files) batch.Items.Add(new(image.RelativePath, image.Folder));
        Store.BeginImport(batch);
        var ignored = Store.IgnoredGroups();
        var seen = new Dictionary<string, List<int>>();
        for (int i = 0; i < files.Count; i++)
        {
            if (token.IsCancellationRequested) break;
            var image = files[i];
            progress?.Invoke($"{i + 1} / {files.Count}    {image.Caption}");
            var item = batch.Items[i];
            try
            {
                FileRetry.Run(() => VerifyExisting(image), retries, token, retry);
                string id = image.Id.ToString("N");
                string firstId = "";
                if (!seen.TryGetValue(image.Checksum, out var prior)) seen[image.Checksum] = prior = [];
                ignored.TryGetValue(image.Checksum, out var groups);
                // Earlier items may still need their first visible match.
                foreach (int index in prior)
                {
                    var previous = batch.Items[index];
                    if (groups != null && groups.Any(g => g.Contains(id) && g.Contains(previous.Resource))) continue;
                    if (firstId == "") firstId = previous.Resource;
                    if (previous.Match == "")
                    {
                        batch.Items[index] = previous with { Match = id };
                        Store.SaveImport(batch, index);
                    }
                    if (groups == null) break;
                }
                prior.Add(i);
                batch.Items[i] = item with { Result = "已检查", Resource = image.Id.ToString("N"),
                    Hash = image.Checksum, Match = firstId, Detail = image.Caption };
            }
            catch (OperationCanceledException) { break; }
            catch (Exception ex) { batch.Items[i] = item with { Result = "失败", Detail = ex.Message }; }
            Store.SaveImport(batch, i);
        }
        batch.State = token.IsCancellationRequested ? "已取消" : "扫描完成";
        Store.SaveImport(batch, -1);
        return batch;
    }

    private static string Join(string path, string part) => path.Length == 0 ? part :
        part.Length == 0 ? path : path + "/" + part;
}
