using ConceptCanvas.ResourceManagement;
using System.IO;
using Doc = ConceptCanvas.ResourceManagement.ResourceStore.Document;
using static ConceptCanvas.ResourceManagement.ResourcePaths;

namespace ConceptCanvas.ResourceImport;

internal sealed class FileImporter(string root, ResourceStore store, string? projectRoot)
{
    private readonly FileIndex files = new(store,projectRoot);

    private sealed class FileIndex(ResourceStore store, string? project)
    {
        internal readonly List<Doc> Originals = store.ListDocuments(null);
        internal readonly List<Doc>? Links = project == null ? null : store.ListDocuments(project);
        internal readonly Dictionary<string,(long Size,DateTime Modified,string Hash)> Digests = [];
    }

    internal void Import(ImportPlan plan, ImportBatch batch,int index,string storage,
        Dictionary<string,Decision> decisions,
        Func<ImportConflict,Decision> ask,CancellationToken token,ManualResetEventSlim? pause)
    {
        var item = batch.Items[index];
        string name = Path.GetFileName(item.Source);
        LibraryRoot.ValidateName(name);
        string folder = Join(plan.Folder,item.Folder);
        string parent = Join(storage,item.Folder);
        bool project = plan.Project != null;
        var all = files.Originals;
        var local = (files.Links ?? all)
            .Where(d => (d.Folder ?? d.Directory).Equals(folder,StringComparison.OrdinalIgnoreCase)).ToList();
        using var input = File.OpenRead(item.Source);
        string Fingerprint(Stream stream)
        {
            using var digest = System.Security.Cryptography.IncrementalHash.CreateHash(
                System.Security.Cryptography.HashAlgorithmName.SHA256);
            byte[] buffer = new byte[81920];
            int read;
            while ((read = stream.Read(buffer)) > 0)
            {
                pause?.Wait(token);
                token.ThrowIfCancellationRequested();
                digest.AppendData(buffer,0,read);
            }
            return Convert.ToHexString(digest.GetHashAndReset());
        }
        string hash = Fingerprint(input);
        Doc? previous = null, reuse = null;
        string? priorHash = null;
        string Hash(Doc d)
        {
            var info = new FileInfo(LibraryRoot.Managed(root,d.Relative));
            if (files.Digests.TryGetValue(d.Id,out var cached) && cached.Size == info.Length && cached.Modified == info.LastWriteTimeUtc)
                return cached.Hash;
            using var file = File.OpenRead(info.FullName);
            string value = Fingerprint(file);
            files.Digests[d.Id]=(info.Length,info.LastWriteTimeUtc,value);
            return value;
        }
        bool Same(string a,string b) => a.Equals(b,StringComparison.OrdinalIgnoreCase);
        bool CanUse(Doc d) => project && local.All(x => x.Id != d.Id);
        string Number(string stem,Func<string,bool> taken)
        {
            string next = stem;
            for (int k=2;taken(next);k++) next = $"{Path.GetFileNameWithoutExtension(stem)} ({k}){Path.GetExtension(stem)}";
            return next;
        }
        Decision Decide(string kind,Doc existing,string original,string suggested,string oldHash,bool link,bool replace)
        {
            var rule = kind == "内容重复" ? plan.OnDuplicate : plan.OnName;
            if (rule == ImportChoice.Skip || rule == ImportChoice.Rename || rule == ImportChoice.Replace && replace ||
                rule == ImportChoice.Reuse && link || rule == ImportChoice.Keep && kind == "内容重复")
                return new(rule.Value,suggested);
            string key = $"file/{kind}/{link}/{replace}";
            if (decisions.TryGetValue(key,out var saved)) return saved with { Name=suggested };
            ImageResource Info(Guid id,string value,string file,string path) =>
                new(id,value,Path.GetExtension(file),0,0,path,file);
            var info = new FileInfo(store.ResolveDocument(existing));
            var answer = ask(new(kind,item.Source,Info(Guid.Empty,hash,original,""),
                Info(Guid.Parse(existing.Id),oldHash,existing.Name,existing.Relative),
                $"{info.Length:N0} 字节 · {info.LastWriteTime:yyyy-MM-dd HH:mm}",suggested,project,link,replace));
            if (answer.Choice == ImportChoice.Cancel) throw new OperationCanceledException();
            if (answer.Repeat) decisions[key] = answer;
            return answer;
        }
        void Finish(string detail,Doc? existing=null)
        {
            batch.Items[index] = item with {Result=existing == null ? "跳过" : "复用",Resource=existing?.Id ?? "",
                Hash=hash,Detail=detail};
            store.SaveImport(batch,index);
        }
        string Rename(Decision answer,string old)
        {
            string value = answer.Name.Trim();
            LibraryRoot.ValidateName(value);
            if (Same(value,old) || !Same(Path.GetExtension(value),Path.GetExtension(old)))
                throw new IOException("请使用不同的名称并保留扩展名。");
            return value;
        }
        while (local.FirstOrDefault(d => Same(d.Name,name)) is {} conflict)
        {
            priorHash = Hash(conflict);
            bool equal = priorHash == hash;
            var answer = Decide("同名",conflict,name,Number(name,n => local.Any(d => Same(d.Name,n))),priorHash,equal,!equal);
            if (answer.Choice == ImportChoice.Rename) { name=Rename(answer,name); continue; }
            if (answer.Choice == ImportChoice.Reuse && equal) { Finish(conflict.Relative,conflict); return; }
            if (answer.Choice == ImportChoice.Replace && !equal) { previous=conflict; break; }
            Finish("同名文件"); return;
        }
        string stored = name;
        if (project)
        {
            var physical = all.Where(d => Same(d.Directory,parent)).ToList();
            while (physical.FirstOrDefault(d => Same(d.Name,stored)) is {} conflict)
            {
                string old = Hash(conflict);
                bool link = old == hash && CanUse(conflict);
                var answer = Decide("全局同名",conflict,stored,Number(stored,n => physical.Any(d => Same(d.Name,n))),old,link,false);
                if (answer.Choice == ImportChoice.Rename) { stored=Rename(answer,stored); continue; }
                if (answer.Choice == ImportChoice.Reuse && link) { reuse=conflict; break; }
                Finish("全局同名"); return;
            }
        }
        int mode = plan.Settings.DuplicateMode;
        if (reuse == null && (previous == null || project) && (mode != 3 || plan.OnDuplicate != null))
        {
            var matches = new List<Doc>();
            foreach (var doc in all)
            {
                pause?.Wait(token);
                token.ThrowIfCancellationRequested();
                if (!Same(Path.GetExtension(doc.Name),Path.GetExtension(stored))) continue;
                var info = new FileInfo(LibraryRoot.Managed(root,doc.Relative));
                try
                {
                    if (info.Exists && info.Length == input.Length && Hash(doc) == hash) matches.Add(doc);
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    // An unrelated locked file is not a verified duplicate.
                }
                if (matches.Count == 2) break;
            }
            if (matches.FirstOrDefault() is {} same)
            {
                batch.Items[index] = item with { MatchPath=same.Relative };
                if (mode == 1 || plan.OnDuplicate != null)
                {
                    var answer = Decide("内容重复",same,name,name,hash,CanUse(same),false);
                    if (answer.Choice == ImportChoice.Skip) { Finish("内容重复"); return; }
                    if (answer.Choice == ImportChoice.Reuse && CanUse(same)) reuse = same;
                }
                else if (mode == 2 && matches.Count == 1 && CanUse(same)) reuse = same;
            }
        }
        string relative = reuse?.Relative ?? (!project && previous != null ? previous.Relative : Join(parent,stored));
        var result = store.ImportDocument(plan.Project,folder,relative,name,input,reuse,previous,hash,priorHash,batch,index,token,pause);
        if (reuse == null)
        {
            if (!project && previous != null) all.Remove(previous);
            all.Add(result);
            files.Digests.Remove(result.Id);
        }
        if (files.Links != null)
        {
            if (previous != null) files.Links.Remove(previous);
            files.Links.Add(result with {Folder=folder,Alias=result.Name == name ? "" : name});
        }
    }
}
