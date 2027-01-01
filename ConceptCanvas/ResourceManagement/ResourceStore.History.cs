using System.IO;
using System.Security.Cryptography;
using System.Text.Json;

namespace ConceptCanvas.ResourceManagement;

internal sealed partial class ResourceManager
{
    internal Task ReplayAsync(Action apply, Guid[] images) => Task.Run(() =>
    {
        lock (_importGate) apply();
        foreach (var id in images) InvalidateImage(id);
        ImagesChanged?.Invoke();
    });
}

internal sealed partial class ResourceStore
{
    internal record Change(Action<bool> Apply, Document[]? Documents = null, Guid[]? Images = null);

    // Project references are virtual. Keep only changed rows, never a copy of the database.
    internal record ProjectRow(string Table,string Scope,string Folder,string Id,string Value,string Note);
    private static HashSet<ProjectRow> ProjectRows(Sqlite db,string pid)
    {
        EnsureFolders(db);
        EnsureDocuments(db);
        EnsureCatalog(db);
        var result = new HashSet<ProjectRow>();
        db.Query("SELECT Path FROM ProjectFolders WHERE ProjectId=?", c => result.Add(new("folder",pid,c(0),"","","")),pid);
        db.Query("SELECT Path FROM PinnedFolders WHERE Scope=?", c => result.Add(new("pin",pid,c(0),"","","")),pid);
        db.Query("SELECT Folder,ResourceId,Alias FROM ProjectImages WHERE ProjectId=?", c => result.Add(new("image",pid,c(0),c(1),c(2),"")),pid);
        db.Query("SELECT Folder,Doc,Alias FROM DocumentLinks WHERE ProjectId=?", c => result.Add(new("doc",pid,c(0),c(1),c(2),"")),pid);
        db.Query("SELECT Folder,Id,Tags,Note FROM Annotations WHERE Scope=?", c => result.Add(new("note",pid,c(0),c(1),c(2),c(3))),pid);
        return result;
    }

    internal HashSet<ProjectRow> ProjectSnapshot(params string?[] projects)
    {
        using var db = Open();
        var rows = new HashSet<ProjectRow>();
        foreach (string? path in projects.Distinct())
            if (path != null && db.Run("SELECT Id FROM Projects WHERE Root=?",ProjectKey(path)) is {} pid)
                rows.UnionWith(ProjectRows(db,pid));
        return rows;
    }

    internal Change? ProjectChange(HashSet<ProjectRow> before,HashSet<ProjectRow> after)
    {
        var added = after.Except(before).ToArray();
        var removed = before.Except(after).ToArray();
        if (added.Length + removed.Length == 0) return null;
        return new(redo => ApplyRows(redo ? removed : added,redo ? added : removed));
    }

    private void ApplyRows(ProjectRow[] remove, ProjectRow[] add)
    {
        using var db = Open();
        db.Run("BEGIN IMMEDIATE");
        var rows = remove.Concat(add).Select(r => r.Scope).Distinct().SelectMany(pid => ProjectRows(db,pid)).ToHashSet();
        if (remove.Any(r => !rows.Remove(r)) || add.Any(rows.Contains)) throw new IOException("项目引用或附加信息已改变。");
        foreach (var folder in remove.Where(r => r.Table == "folder"))
            if (rows.Any(r => r.Scope == folder.Scope && Inside(r.Folder,folder.Folder)))
                throw new IOException("项目子库中有新的内容。");
        foreach (var r in remove)
        {
            switch (r.Table)
            {
                case "folder": db.Run("DELETE FROM ProjectFolders WHERE ProjectId=? AND Path=?",r.Scope,r.Folder); break;
                case "pin": db.Run("DELETE FROM PinnedFolders WHERE Scope=? AND Path=?",r.Scope,r.Folder); break;
                case "image": db.Run("DELETE FROM ProjectImages WHERE ProjectId=? AND Folder=? AND ResourceId=?",r.Scope,r.Folder,r.Id); break;
                case "doc": db.Run("DELETE FROM DocumentLinks WHERE ProjectId=? AND Folder=? AND Doc=?",r.Scope,r.Folder,r.Id); break;
                case "note": db.Run("DELETE FROM Annotations WHERE Scope=? AND Folder=? AND Id=?",r.Scope,r.Folder,r.Id); break;
            }
        }
        foreach (var r in add)
        {
            switch (r.Table)
            {
                case "folder": db.Run("INSERT INTO ProjectFolders(ProjectId,Path) VALUES(?,?)",r.Scope,r.Folder); break;
                case "pin": db.Run("INSERT INTO PinnedFolders VALUES(?,?)",r.Scope,r.Folder); break;
                case "image": db.Run("INSERT INTO ProjectImages VALUES(?,?,?,?)",r.Scope,r.Id,r.Folder,r.Value); break;
                case "doc": db.Run("INSERT INTO DocumentLinks VALUES(?,?,?,?)",r.Scope,r.Folder,r.Id,r.Value); break;
                case "note": db.Run("INSERT INTO Annotations VALUES(?,?,?,?,?)",r.Scope,r.Folder,r.Id,r.Value,r.Note); break;
            }
        }
        db.Run("COMMIT");
    }

    internal Change MoveFromPending(ImageResource original,string source,string destination)
    {
        string? batch = null, created = null;
        using (var db = Open())
        {
            EnsureUncheck(db);
            db.Query("SELECT Batch,Created FROM UncheckItems WHERE Id=? AND Path=?",c =>
                { batch = c(0); created = c(1); },original.Id.ToString("N"),original.RelativePath);
        }
        var next = Transfer(null,null,source,destination,original,false).Image!;
        return new(redo =>
        {
            if (redo) { Transfer(null,null,source,destination,original,false,replay:next); return; }
            // This is an exact reversal of a prior move, not a general destination for user files.
            using var db = Open();
            db.Run("BEGIN IMMEDIATE");
            var rollback = new Stack<Action>();
            try
            {
                var result = TransferFile(db,next,source,false,null,rollback,original);
                if (result.RelativePath != original.RelativePath) throw new IOException("待整理位置已变化。");
                if (batch != null) TrackUncheck(db,original.Id.ToString("N"),batch,created!,original.RelativePath);
                db.Run("COMMIT");
            }
            catch
            {
                while (rollback.TryPop(out var restore)) restore();
                throw;
            }
        }, Images:[original.Id]);
    }

    internal Change ArchiveChange(bool created, TrashPlan[] images, FolderRemoval? folder = null, Document? text = null)
    {
        Document[] docs = folder?.Texts ?? (text == null ? [] : [text]);
        return new(redo =>
        {
            if (redo == created) RestoreGroup(images,docs,folder);
            else if (text != null) RemoveDocument(text,null);
            else Trash(images,folder);
        },docs,images.Select(p => p.Image.Id).ToArray());
    }

    // Undo a deletion only at the exact original paths. Never auto-number or overwrite on replay.
    private void RestoreGroup(TrashPlan[] images,Document[] docs,FolderRemoval? folder)
    {
        using var db = Open();
        EnsureImports(db);
        db.Run("BEGIN IMMEDIATE");
        var moved = new Stack<(string Original,string Backup)>();
        var created = new Stack<string>();
        try
        {
            if (folder != null)
                foreach (string dir in folder.Paths)
                {
                    string path = LibraryRoot.Managed(root,Path.GetRelativePath(root,dir).Replace('\\','/'));
                    if (Path.Exists(path) || !Directory.Exists(Path.GetDirectoryName(path)))
                        throw new IOException("原目录已被占用或上级目录不存在。");
                    Directory.CreateDirectory(path);
                    created.Push(path);
                }
            foreach (var pin in folder?.Pins ?? [])
                db.Run("INSERT OR IGNORE INTO PinnedFolders VALUES('',?)",pin);
            foreach (var doc in docs)
            {
                string source = DocumentBackup(doc.Id);
                if (db.Run("SELECT Path FROM Documents WHERE Id=? AND Backup=?",doc.Id,Path.GetFileName(source)) != doc.Relative)
                    throw new IOException("文档备份已失效。");
                string path = DocumentPath(root,doc.Relative);
                File.Move(source,path);
                moved.Push((source,path));
                db.Run("UPDATE Documents SET Backup=NULL,Removed=NULL WHERE Id=?",doc.Id);
            }
            foreach (var plan in images)
            {
                var image = plan.Image;
                string key = image.Id.ToString("N");
                var leaf = DeletedBackup(db,image.Id) ?? throw new IOException("原图已还原或备份已清除。");
                var data = db.Run("SELECT Original FROM OldImages WHERE Backup=?",leaf);
                if (data == null || JsonSerializer.Deserialize<ImageResource>(data) != image ||
                    FolderNames(db,Path.GetDirectoryName(image.RelativePath)!,null).Contains(image.Caption))
                    throw new IOException("备份已变化或原位置存在同名图片。");
                string backup = LibraryRoot.BackupFile(root,leaf);
                using var stream = File.Open(backup,FileMode.Open,FileAccess.Read,FileShare.Read | FileShare.Delete);
                if (Convert.ToHexString(SHA256.HashData(stream)) != image.Checksum) throw new IOException("备份校验失败。");
                string path = LibraryRoot.ImageFile(root,image.RelativePath);
                File.Move(backup,path);
                moved.Push((backup,path));
                db.Run("UPDATE Resources SET Kind='Image',Path=?,Checksum=?,Name=? WHERE Id=?",image.RelativePath,image.Checksum,image.Name,key);
                db.Run("INSERT INTO Images VALUES(?,?,?)",key,image.Width.ToString(),image.Height.ToString());
                db.Run("DELETE FROM OldImages WHERE Backup=?",leaf);
            }
            db.Run("COMMIT");
        }
        catch
        {
            UndoArchive(moved);
            foreach (string dir in created) Directory.Delete(dir,false);
            throw;
        }
    }
}
