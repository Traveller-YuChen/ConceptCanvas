using System.IO;
using System.Security.Cryptography;
using System.Text.Json;

namespace ConceptCanvas.ResourceManagement;

internal sealed partial class ResourceStore
{
    internal record MergeOption(ImageResource Image, int Projects, int Elements, bool HasNotes)
    {
        internal string Label => $"{Image.Caption}  ·  {Projects} 个项目引用  ·  {Elements} 个已登记画布元素" +
            (HasNotes ? "  ·  有全局标签或备注" : "");
    }

    internal MergeOption[] MergeOptions(string batch, string hash)
    {
        using var db = Open();
        EnsureCatalog(db);
        return Options(db, batch, hash);
    }

    private static MergeOption[] Options(Sqlite db, string batch, string hash)
    {
        var ids = ReadItems(db, batch).Where(i => i.Hash == hash && i.Match != "")
            .SelectMany(i => new[] { i.Resource, i.Match }).Where(id => id != "").Distinct().ToArray();
        if (ids.Length < 2) throw new IOException("该组没有独立副本。");
        List<MergeOption> options = [];
        foreach (string id in ids)
            db.Query("""
                SELECT r.Id,r.Checksum,r.Path,i.PixelWidth,i.PixelHeight,r.Name,
                    (SELECT COUNT(*) FROM ProjectImages WHERE ResourceId=r.Id),
                    (SELECT COUNT(*) FROM Refs WHERE ResourceId=r.Id),
                    EXISTS(SELECT 1 FROM Annotations WHERE Id=r.Id AND Scope='')
                FROM Resources r JOIN Images i ON i.Id=r.Id
                WHERE r.Kind='Image' AND r.Id=? AND r.Checksum=?
                """, c => options.Add(new(ReadImage(c), int.Parse(c(6)), int.Parse(c(7)), c(8) == "1")), id, hash);
        if (options.Count != ids.Length) throw new IOException("组内资源已合并或已变化，请重新扫描。");
        return options.ToArray();
    }

    internal void Merge(string batch, string hash, MergeOption[] expected, Guid keep)
    {
        using var db = Open();
        EnsureCatalog(db);
        EnsureDecisions(db);
        EnsureImports(db);
        db.Run("BEGIN IMMEDIATE");
        var options = Options(db, batch, hash);
        if (!options.SequenceEqual(expected) || !options.Any(o => o.Image.Id == keep))
            throw new IOException("资源或引用已变化，请重新查看。");
        string target = keep.ToString("N");
        var copies = options.Where(o => o.Image.Id != keep).ToArray();
        if (copies.Any(o => o.HasNotes)) throw new IOException("副本有全局标签或备注，请先整理，或将其选为保留项。");
        var bin = Path.Combine(root, "RecycleBin");
        string now = DateTime.UtcNow.ToString("O");
        var files = new List<FileStream>();
        var moved = new Stack<(string Original, string Backup)>();
        try
        {
            var paths = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var option in options)
            {
                var image = option.Image;
                string path = LibraryRoot.ImageFile(root, image.RelativePath);
                if (!paths.Add(path)) throw new IOException("多个资源指向相同文件，已停止。");
                var stream = File.Open(path, FileMode.Open, FileAccess.Read,
                    image.Id == keep ? FileShare.Read : FileShare.Read | FileShare.Delete);
                files.Add(stream);
                if (Convert.ToHexString(SHA256.HashData(stream)) != hash)
                    throw new IOException("实际文件内容已变化，请重新扫描。");
            }
            Directory.CreateDirectory(bin);
            LibraryRoot.Check(root);
            foreach (var option in copies)
            {
                var image = option.Image;
                string old = image.Id.ToString("N");
                if (db.Run("""
                    SELECT 1 FROM ProjectImages a JOIN ProjectImages b
                    ON a.ProjectId=b.ProjectId AND a.Folder=b.Folder
                    WHERE a.ResourceId=? AND b.ResourceId=?
                    """, old, target) != null)
                    throw new IOException("同一项目目录有多个引用，请先整理别名或移动引用。");
                db.Run("UPDATE ProjectImages SET ResourceId=?,Alias=CASE WHEN Alias='' THEN ? ELSE Alias END WHERE ResourceId=?",
                    target, image.Caption, old);
                db.Run("UPDATE Annotations SET Id=? WHERE Id=?", target, old);
                db.Run("UPDATE Refs SET ResourceId=? WHERE ResourceId=?", target, old);
                db.Run("UPDATE OR IGNORE RecentImages SET Id=? WHERE Id=?", target, old);
                db.Run("DELETE FROM RecentImages WHERE Id=?", old);
                db.Run("DELETE FROM Images WHERE Id=?", old);
                db.Run("UPDATE Resources SET Path=? WHERE Kind='Redirect' AND Path=?", target, old);
                db.Run("UPDATE Resources SET Kind='Redirect',Path=?,Checksum=NULL WHERE Id=?", target, old);
                string leaf = Guid.NewGuid().ToString("N") + image.Extension;
                db.Run("INSERT INTO OldImages VALUES(?,?,?,?)", leaf, batch, JsonSerializer.Serialize(image), now);
                string original = LibraryRoot.ImageFile(root, image.RelativePath), backup = Path.Combine(bin, leaf);
                File.Move(original, backup);
                moved.Push((original, backup));
            }
            db.Run("INSERT OR REPLACE INTO DuplicateDecisions VALUES(?,?,?,?,?)", batch, hash, "已合并",
                JsonSerializer.Serialize(options.Select(o => o.Image.Id.ToString("N"))), now);
            db.Run("COMMIT");
        }
        catch
        {
            UndoArchive(moved);
            throw;
        }
        finally { foreach (var file in files) file.Dispose(); }
    }
}
