using System.IO;
using System.Security.Cryptography;
using System.Text.Json;

namespace ConceptCanvas.ResourceManagement;

internal sealed partial class ResourceManager
{
    internal void InvalidateImage(Guid id)
    {
        foreach (var key in Store.RedirectsTo(id).Prepend(id))
        {
            Cache.Invalidate(key);
            Replaced?.Invoke(key);
        }
    }

    internal Task<ImageResource> RestoreAsync(ResourceStore.BinItem item, bool independent) => Task.Run(() =>
    {
        ImageResource restored;
        lock (_importGate) restored = Store.Restore(item, independent);
        if (!independent) InvalidateImage(restored.Id);
        ImagesChanged?.Invoke();
        return restored;
    });
}

internal sealed partial class ResourceStore
{
    internal record BinItem(string Leaf, string Batch, string Created, ImageResource? Original,
        ImageResource? Current, string Problem, bool Deleted = false, bool ArchivedVersion = false, RepairTarget? Repair = null, Document? Text = null)
    {
        public string Label => Original == null ? "需要检查" : Deleted ? "已删除原图" : Current != null || ArchivedVersion ? "历史版本" : "独立副本";
        public string Title => Text != null ? "已删除文件  ·  " + Text.Name : $"{Label}  ·  {Original?.Caption ?? Repair?.Image.Caption ?? Leaf}";
        public string Detail => Text != null ? Text.Relative + "  ·  " + Created : Original == null ? Leaf :
            $"{Original.RelativePath}\n{Created}  ·  批次 {Batch}";
        public string Warning => Problem;
    }

    private static ImageResource? ActiveImage(Sqlite db, Guid id)
    {
        ImageResource? result = null;
        db.Query("""
            SELECT r.Id,r.Checksum,r.Path,i.PixelWidth,i.PixelHeight,r.Name
            FROM Resources r JOIN Images i ON i.Id=r.Id WHERE r.Id=? AND r.Kind='Image'
            """, c => result = ReadImage(c), id.ToString("N"));
        return result;
    }

    private static string FileDigest(string path)
    {
        using var input = File.OpenRead(path);
        return Convert.ToHexString(SHA256.HashData(input));
    }

    private static void VerifyBytes(string path, string hash)
    {
        if (FileDigest(path) != hash) throw new IOException("文件内容与索引不一致。");
    }

    internal List<BinItem> BinItems(bool audit = false, CancellationToken token = default, int retries = 0, Action? retry = null)
    {
        List<BinItem> result = [];
        var known = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        List<(string Leaf, string Batch, string Data, string Created)> backups = [];
        List<ImageResource> indexed = [];
        var sources = new Dictionary<string,List<string>>();
        void Source(string hash, string path)
        {
            if (!sources.TryGetValue(hash, out var list)) sources[hash] = list = [];
            list.Add(path);
        }
        void Orphan(string path, string reason)
        {
            token.ThrowIfCancellationRequested();
            try
            {
                if (ResourceManager.Supports(path) && !File.GetAttributes(path).HasFlag(FileAttributes.ReparsePoint))
                    Source(FileDigest(path), path);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { reason += " " + ex.Message; }
            result.Add(new(path, "", "", null, null, reason));
        }
        bool InspectFile(ImageResource image, string path, string? backup, string batch)
        {
            if (Directory.Exists(path)) throw new IOException("预期的文件位置已被目录占用。");
            token.ThrowIfCancellationRequested();
            string? actual = null;
            if (File.Exists(path)) FileRetry.Run(() => actual = FileDigest(path), retries, token, retry);
            if (actual == image.Checksum)
            {
                Source(actual, path);
                return true;
            }
            string kind = backup == null ? "在用图片" : "回收站备份";
            string message = actual == null ? "文件缺失" : "内容与索引不一致";
            result.Add(new(path, batch, "", null, null, $"{kind} · {message}",
                Repair: new(image, backup, batch, actual, [])));
            return false;
        }
        Dictionary<Guid, ImageResource> current = [];
        using var db = Open();
        EnsureImports(db);
        EnsureDocuments(db);
        db.Run("BEGIN");
        db.Query("SELECT Id,Path,Backup,Removed FROM Documents WHERE Backup IS NOT NULL ORDER BY Removed DESC", c =>
        {
            known.Add(c(2));
            if (!audit) result.Add(new(c(2),"",c(3),null,null,
                File.Exists(DocumentBackup(c(0))) ? "" : "文件备份缺失",Deleted:true,Text:new(c(0),c(1))));
        });
        db.Query("SELECT Backup,Batch,Original,Created FROM OldImages ORDER BY rowid DESC",
            c => backups.Add((c(0), c(1), c(2), c(3))));
        if (audit)
            db.Query("""
                SELECT r.Id,r.Checksum,r.Path,i.PixelWidth,i.PixelHeight,r.Name FROM Resources r
                LEFT JOIN Images i ON i.Id=r.Id WHERE r.Kind='Image'
                """, c =>
            {
                try { indexed.Add(ReadImage(c)); }
                catch (Exception ex) when (ex is FormatException or OverflowException)
                { result.Add(new(c(2), "", "", null, null, "图片索引不完整，无法安全修复。")); }
            });
        // Release the read transaction before hashing files. Restore always rechecks the live row.
        db.Run("COMMIT");
        foreach (var (leaf, batch, data, timestamp) in backups)
        {
            token.ThrowIfCancellationRequested();
            known.Add(leaf);
            try
            {
                var image = JsonSerializer.Deserialize<ImageResource>(data) ?? throw new IOException("缺少备份信息。");
                if (image.Id == Guid.Empty || string.IsNullOrWhiteSpace(image.RelativePath) ||
                    string.IsNullOrWhiteSpace(image.Checksum) || image.Name == null)
                    throw new IOException("备份信息不完整。");
                string path = LibraryRoot.BackupFile(root, leaf);
                LibraryRoot.ImageFile(root, image.RelativePath);
                if (audit && !InspectFile(image, path, leaf, batch)) continue;
                if (!audit && !File.Exists(path)) throw new IOException("备份缺失，请检查文件与索引。");
                string created = DateTime.TryParse(timestamp, out var date) ? date.ToLocalTime().ToString("yyyy-MM-dd HH:mm:ss") : timestamp;
                if (!current.TryGetValue(image.Id, out var live) && ActiveImage(db, image.Id) is { } activeImage)
                    current[image.Id] = live = activeImage;
                string? deleted = live == null ? DeletedBackup(db, image.Id) : null;
                result.Add(new(leaf, batch, created, image, live, "", deleted == leaf, deleted != null && deleted != leaf));
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException or ArgumentException)
            {
                result.Add(new(leaf, batch, timestamp, null, null, ex.Message));
            }
        }
        if (audit)
        {
            string bin = LibraryRoot.Bin(root);
            if (Directory.Exists(bin))
                foreach (string file in Directory.EnumerateFiles(bin))
                    if (!known.Contains(Path.GetFileName(file)))
                        Orphan(file, "回收站文件没有索引，已保留。");
            var active = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var image in indexed)
            {
                token.ThrowIfCancellationRequested();
                string relative = image.RelativePath;
                try
                {
                    string path = LibraryRoot.ImageFile(root, relative);
                    active.Add(path);
                    InspectFile(image, path, null, "");
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
                {
                    result.Add(new(relative, "", "", null, null, "在用图片异常 · " + ex.Message));
                }
            }
            foreach (string path in LibraryRoot.ImageFiles(root, "*"))
                if (ResourceManager.Supports(path) && !active.Contains(path))
                    Orphan(path, "图片没有索引，已保留。");
            for (int i = 0; i < result.Count; i++)
            {
                if (result[i].Repair is not { } repair) continue;
                var paths = sources.GetValueOrDefault(repair.Image.Checksum) ?? [];
                result[i] = result[i] with
                {
                    Repair = repair with { Sources = paths },
                    Problem = result[i].Problem + $" · 可用候选 {paths.Count} 项"
                };
            }
        }
        return result.OrderByDescending(row => row.Problem.Length > 0).ToList();
    }

    private static string? DeletedBackup(Sqlite db, Guid id) =>
        db.Run("SELECT Path FROM Resources WHERE Id=? AND Kind='Deleted'", id.ToString("N"));

    internal ImageResource Restore(BinItem item, bool independent)
    {
        var original = item.Original ?? throw new IOException("该记录无法恢复。");
        using var db = Open();
        db.Run("BEGIN IMMEDIATE");
        string? data = db.Run("SELECT Original FROM OldImages WHERE Backup=? AND Batch=?", item.Leaf, item.Batch);
        if (data == null || JsonSerializer.Deserialize<ImageResource>(data) != original)
            throw new IOException("备份记录已变化，请刷新。");
        var current = ActiveImage(db, original.Id);
        bool reconnect = DeletedBackup(db, original.Id) == item.Leaf;
        if (item.Deleted != reconnect || reconnect && independent)
            throw new IOException("删除记录已变化或恢复方式无效，请刷新。");
        if (!independent && !reconnect && (current == null || current != item.Current))
            throw new IOException("当前版本已变化，请刷新后重新确认。");

        string backup = LibraryRoot.BackupFile(root, item.Leaf);
        Guid id = independent ? Guid.NewGuid() : original.Id;
        string key = id.ToString("N");
        using var stream = File.Open(backup, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete);
        if (stream.Length is <= 0 or > 32 * 1024 * 1024) throw new IOException("备份大小异常。");
        var image = ResourceManager.Inspect(stream, id, independent || reconnect ? original.Caption : current!.Caption);
        if (image.Checksum != original.Checksum || image.Width != original.Width || image.Height != original.Height)
            throw new IOException("备份内容已变化，无法恢复。");

        string folder = Path.GetDirectoryName(independent || reconnect ? original.RelativePath : current!.RelativePath)!;
        string directory = LibraryRoot.Managed(root, folder);
        Directory.CreateDirectory(directory);
        string name = image.Name;
        if (independent || reconnect)
        {
            var names = FolderNames(db, folder, null);
            name = AvailableName(image.Name, names);
        }
        string stem = $"{key}-{image.Checksum}";
        string relative = reconnect ? original.RelativePath : Path.Combine(folder, stem + image.Extension);
        for (int n = 2; ; n++)
        {
            string candidate = LibraryRoot.ImageFile(root, relative);
            if (!Path.Exists(candidate) && db.Run("SELECT 1 FROM Resources WHERE Kind='Image' AND Path=? COLLATE NOCASE", relative) == null) break;
            relative = Path.Combine(folder, $"{stem}~{n}{image.Extension}");
        }
        image = image with { Name = name, RelativePath = relative };
        string target = LibraryRoot.ImageFile(root, relative);
        string? previous = null, archived = null;
        bool published = false;
        try
        {
            if (reconnect)
                db.Run("UPDATE Resources SET Kind='Image',Path=?,Checksum=?,Name=? WHERE Id=?", relative, image.Checksum, name, key);
            else if (independent)
                db.Run("INSERT INTO Resources VALUES(?,'Image',?,?,?)", key, relative, image.Checksum, name);
            else
            {
                previous = LibraryRoot.ImageFile(root, current!.RelativePath);
                VerifyBytes(previous, current.Checksum);
                string leaf = Guid.NewGuid().ToString("N") + current.Extension;
                string nextBackup = LibraryRoot.BackupFile(root, leaf);
                db.Run("INSERT INTO OldImages VALUES(?,?,?,?)", leaf, item.Batch, JsonSerializer.Serialize(current), DateTime.UtcNow.ToString("O"));
                db.Run("UPDATE Resources SET Path=?,Checksum=?,Name=? WHERE Id=?", relative, image.Checksum, name, key);
                File.Move(previous, nextBackup);
                archived = nextBackup;
            }
            db.Run("INSERT OR REPLACE INTO Images VALUES(?,?,?)", key, image.Width.ToString(), image.Height.ToString());
            File.Move(backup, target);
            published = true;
            db.Run("DELETE FROM OldImages WHERE Backup=?", item.Leaf);
            db.Run("COMMIT");
            return image;
        }
        catch
        {
            try { if (published) File.Move(target, backup); }
            finally { if (archived != null) File.Move(archived, previous!); }
            throw;
        }
    }
}
