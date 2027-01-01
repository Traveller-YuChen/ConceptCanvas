using System.IO;

namespace ConceptCanvas.ResourceManagement;

internal sealed partial class ResourceStore
{
    internal void EnsureImportFolder(string folder,HashSet<string> seen,ImportBatch batch)
    {
        if (seen.Contains(folder)) return;
        string path = LibraryRoot.Managed(root,folder);
        if (!Directory.Exists(path))
        {
            int slash = folder.LastIndexOf('/');
            if (slash > 0) EnsureImportFolder(folder[..slash],seen,batch);
            Directory.CreateDirectory(path);
            if (slash > 0 && folder != "images/Uncheck")
            {
                bool removed = false;
                batch.Changes.Add(new(redo =>
                {
                    var dir = LibraryRoot.Managed(root,folder);
                    if (!redo)
                    {
                        removed = false;
                        if (Directory.Exists(dir) && !Directory.EnumerateFileSystemEntries(dir).Any())
                        {
                            Directory.Delete(dir,false);
                            removed = true;
                        }
                    }
                    else if (removed)
                    {
                        if (Path.Exists(dir)) throw new IOException("目录已被占用。");
                        Directory.CreateDirectory(dir);
                    }
                }));
            }
        }
        seen.Add(folder);
    }

    internal void ImportEmptyProjectFolder(string project,string folder)
    {
        CheckFolder(folder);
        using var db = Open();
        db.Run("BEGIN IMMEDIATE");
        Remember(db,ProjectId(db,project),folder);
        db.Run("COMMIT");
    }

    internal Change ImportImageChange(ImageResource image,ImageResource? previous,string batch)
    {
        if (previous == null)
        {
            // Project links from this import are removed before original files on undo.
            return ArchiveChange(true,[new TrashPlan(image,[])]);
        }
        ImageResource expected = image;
        return new(redo =>
        {
            var target = redo ? image : previous;
            var old = BinItems().FirstOrDefault(x => x.Batch == batch && x.Original?.Id == image.Id &&
                x.Original.Checksum == target.Checksum && x.Current == expected);
            if (old == null) throw new IOException("图片已更改或历史版本已失效。");
            expected = Restore(old,false);
        },Images:[image.Id]);
    }

    internal Document ImportDocument(string? project,string folder,string relative,string name,Stream input,
        Document? reuse,Document? previous,string hash,string? expected,ImportBatch batch,int index,
        CancellationToken token,ManualResetEventSlim? pause)
    {
        string target = DocumentPath(root,relative);
        bool replace = previous != null && project == null;
        string id = reuse?.Id ?? (replace ? previous!.Id : Guid.NewGuid().ToString("N"));
        var doc = reuse ?? new Document(id,relative);
        using var staged = reuse == null ? StagedImage.Write(root,input,token,pause) : null;
        using var db = Open();
        db.Run("BEGIN IMMEDIATE");
        EnsureDocuments(db);
        token.ThrowIfCancellationRequested();
        if (reuse != null || replace)
        {
            if (db.Run("SELECT Path FROM Documents WHERE Id=? AND Backup IS NULL",id) != doc.Relative ||
                FileDigest(target) != (replace ? expected : hash)) throw new IOException("目标文件已改变，请重新导入。");
        }
        else
        {
            if (Path.Exists(target)) throw new IOException("目标名称已被占用。");
            db.Run("INSERT INTO Documents(Id,Path) VALUES(?,?)",id,relative);
        }
        if (project != null)
        {
            string pid = ProjectId(db,project);
            Remember(db,pid,folder);
            if (previous != null)
            {
                if (!Documents(db,pid).Contains(previous)) throw new IOException("原项目引用已改变。");
                db.Run("DELETE FROM DocumentLinks WHERE ProjectId=? AND Folder=? AND Doc=?",pid,folder,previous.Id);
            }
            if (Documents(db,pid).Any(d => d.Folder == folder && d.Name.Equals(name,StringComparison.OrdinalIgnoreCase)))
                throw new IOException("项目名称已被占用。");
            db.Run("INSERT INTO DocumentLinks(ProjectId,Folder,Doc,Alias) VALUES(?,?,?,?)",pid,folder,id,
                doc.Name == name ? "" : name);
        }
        var item = batch.Items[index];
        batch.Items[index] = item with { Result = previous != null ? "替换" : reuse == null ? "导入" : "复用",
            Resource=id,Hash=hash,Detail=doc.Relative + (item.MatchPath=="" ? "" : " · 同内容 "+item.MatchPath),PreviousId=previous?.Id };
        Log(db,batch,index);
        string backupId = Guid.NewGuid().ToString("N");
        string backup = DocumentBackup(backupId);
        if (replace)
        {
            Directory.CreateDirectory(LibraryRoot.Bin(root));
            db.Run("INSERT INTO Documents VALUES(?,?,?,?)",backupId,relative,Path.GetFileName(backup),batch.Created);
            staged!.Replace(target,backup);
        }
        else staged?.Publish(target);
        try { db.Run("COMMIT"); }
        catch { if (replace) File.Replace(backup,target,null); throw; }
        staged?.Commit();
        if (reuse != null) return doc;
        if (replace)
        {
            batch.Changes.Add(new(redo =>
            {
                var file = ResolveDocument(doc);
                var prior = DocumentBackup(backupId);
                if (FileDigest(file) != (redo ? expected : hash) || FileDigest(prior) != (redo ? hash : expected))
                    throw new IOException("原件或备份已变化。");
                var temp = DocumentBackup(Guid.NewGuid().ToString("N"));
                File.Replace(prior,file,temp);
                try { File.Move(temp,prior); }
                catch { File.Replace(temp,file,prior); throw; }
            },[doc]));
        }
        else
        {
            var archive = ArchiveChange(true,[],text:doc);
            batch.Changes.Add(new(redo =>
            {
                if (!redo)
                {
                    using var check = Open();
                    if (check.Run("SELECT 1 FROM DocumentLinks WHERE Doc=?",id) != null ||
                        FileDigest(ResolveDocument(doc)) != hash) throw new IOException("文件已修改或已有其他引用。");
                }
                archive.Apply(redo);
            },[doc]));
        }
        return doc;
    }
}
