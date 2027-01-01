using System.IO;
using System.Security.Cryptography;
using System.Text.Json;

namespace ConceptCanvas.ResourceManagement;

internal sealed partial class ResourceManager
{
    internal Task TrashAsync(ResourceStore.TrashPlan[] plans, ResourceStore.FolderRemoval? folder = null) => Task.Run(() =>
    {
        lock (_importGate) Store.Trash(plans,folder);
        foreach (var plan in plans) InvalidateImage(plan.Image.Id);
        ImagesChanged?.Invoke();
    });
}

internal sealed partial class ResourceStore
{
    internal record TrashPlan(ImageResource Image, string[] References)
    {
        public string Title => Image.Caption + "  ·  " + Image.RelativePath;
        public string Detail => References.Length == 0 ? "暂无已登记引用" : string.Join("\n", References);
    }

    internal TrashPlan[] PlanTrash(IEnumerable<ImageResource> images)
    {
        using var db = Open();
        db.Run("BEGIN");
        var plans = images.DistinctBy(i => i.Id).Select(i => PlanTrash(db, i)).ToArray();
        db.Run("COMMIT");
        return plans;
    }

    private static TrashPlan PlanTrash(Sqlite db, ImageResource image)
    {
        if (ActiveImage(db, image.Id) != image)
            throw new IOException("原图已变化，请刷新后重新选择。");
        string id = image.Id.ToString("N");
        List<string> lines = [];
        db.Query("""
            SELECT COALESCE(p.Root,i.ProjectId),i.Folder,i.Alias FROM ProjectImages i
            LEFT JOIN Projects p ON p.Id=i.ProjectId WHERE i.ResourceId=? ORDER BY 1,2,3
            """, c => lines.Add($"项目  ·  {c(0)} / {c(1)}  ·  {(c(2) == "" ? image.Caption : c(2))}"), id);
        db.Query("""
            SELECT COALESCE(c.Path,r.CanvasId),COUNT(*) FROM Refs r
            LEFT JOIN Canvases c ON c.Id=r.CanvasId WHERE r.ResourceId=? GROUP BY r.CanvasId ORDER BY 1,r.CanvasId
            """, c => lines.Add($"画布  ·  {c(0)}  ·  {c(1)} 个元素"), id);
        db.Query("SELECT Id FROM Resources WHERE Kind='Redirect' AND Path=? ORDER BY Id",
            c => lines.Add("旧 ID  ·  " + c(0)), id);
        return new(image, lines.ToArray());
    }

    internal void Trash(TrashPlan[] plans, FolderRemoval? folder = null)
    {
        if (folder == null && plans.Length == 0) throw new IOException("请先选择全局图片。");
        using var db = Open();
        EnsureImports(db);
        db.Run("BEGIN IMMEDIATE");
        string batch = "删除-" + Guid.NewGuid().ToString("N");
        string now = DateTime.UtcNow.ToString("O");
        Directory.CreateDirectory(LibraryRoot.Bin(root));
        List<string> removed = [];
        var moved = new Stack<(string Original, string Backup)>();
        try
        {
            if (folder != null)
            {
                if (folder.Project != null || !ReferenceEquals(plans,folder.Images)) throw new IOException("删除计划不匹配。");
                CheckRemoval(db,folder);
                EnsureCatalog(db);
                foreach (var doc in folder.Texts) ArchiveDocument(db,doc,moved);
            }
            foreach (var plan in plans)
            {
                var image = plan.Image;
                if (!PlanTrash(db, image).References.SequenceEqual(plan.References))
                    throw new IOException("已知引用发生变化，请重新确认。");
                string path = LibraryRoot.ImageFile(root, image.RelativePath);
                string leaf = Guid.NewGuid().ToString("N") + image.Extension;
                string backup = LibraryRoot.BackupFile(root, leaf);
                using var input = File.Open(path, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete);
                if (Convert.ToHexString(SHA256.HashData(input)) != image.Checksum)
                    throw new IOException("文件内容已变化：" + image.Caption);
                string id = image.Id.ToString("N");
                // Keep the ID reserved and leave canvas, project and annotation rows intact.
                db.Run("INSERT INTO OldImages VALUES(?,?,?,?)", leaf, batch, JsonSerializer.Serialize(image), now);
                db.Run("DELETE FROM Images WHERE Id=?", id);
                db.Run("UPDATE Resources SET Kind='Deleted',Path=? WHERE Id=?", leaf, id);
                File.Move(path, backup);
                moved.Push((path, backup));
            }
            if (folder != null)
                foreach (string dir in folder.Paths.Reverse())
                {
                    db.Run("DELETE FROM PinnedFolders WHERE Scope='' AND Path=?",Path.GetRelativePath(root,dir).Replace('\\','/'));
                    Directory.Delete(dir,false);
                    removed.Add(dir);
                }
            db.Run("COMMIT");
        }
        catch
        {
            if (folder != null && folder.Project == null && ReferenceEquals(plans,folder.Images))
                foreach (string dir in removed.AsEnumerable().Reverse()) Directory.CreateDirectory(dir);
            UndoArchive(moved);
            throw;
        }
    }

    private static void UndoArchive(Stack<(string Original, string Backup)> moved)
    {
        List<string> failed = [];
        foreach (var pair in moved)
        {
            try { File.Move(pair.Backup, pair.Original); }
            catch (Exception) { failed.Add(pair.Backup); }
        }
        if (failed.Count > 0) throw new IOException("无法还原以下文件，请保留备份：" + string.Join("、", failed));
    }
}
