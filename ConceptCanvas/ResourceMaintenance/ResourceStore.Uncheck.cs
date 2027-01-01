using System.Globalization;
using System.IO;
using System.Text.Json;

namespace ConceptCanvas.ResourceManagement;

internal sealed partial class ResourceStore
{
    private const string Uncheck = "images/Uncheck/";
    private const int BatchLimit = 50;

    internal record OrganizeResult(int Moved, int Pending, List<string> Errors)
    {
        internal string Summary => $"已整理 {Moved} 张，未到期 {Pending} 张，异常 {Errors.Count} 项";
    }

    internal static string Bucket(DateTime created, DateTime now, bool early)
    {
        var age = now - created;
        if (age < TimeSpan.Zero || !early && age.TotalDays < 1) return "";
        if (age.TotalDays < 7) return FormattableString.Invariant($"按日-{created:yyyy-MM-dd}");
        if (age.TotalDays < 30) return $"按周-{ISOWeek.GetYear(created):D4}-W{ISOWeek.GetWeekOfYear(created):D2}";
        if (now < created.AddYears(1)) return FormattableString.Invariant($"按月-{created:yyyy-MM}");
        return FormattableString.Invariant($"按年-{created:yyyy}");
    }

    private static void TrackUncheck(Sqlite db, string id, string batch, string created, string path)
    {
        db.Run("INSERT OR IGNORE INTO UncheckItems VALUES(?,?,?,?)", id, batch, created, path);
    }

    // Called inside a write transaction. Older libraries need proof from the import log as well as the path.
    private static void EnsureUncheck(Sqlite db)
    {
        if (db.Run("SELECT 1 FROM sqlite_master WHERE type='table' AND name='UncheckItems'") != null) return;
        db.Run("CREATE TABLE UncheckItems(Id TEXT PRIMARY KEY, Batch TEXT, Created TEXT, Path TEXT)");
        db.Run("CREATE TABLE UncheckFolders(Path TEXT PRIMARY KEY)");
        if (db.Run("SELECT 1 FROM sqlite_master WHERE type='table' AND name='ImportItems'") == null) return;
        db.Query("""
            SELECT b.Id,b.Created,i.Data FROM ImportBatches b JOIN ImportItems i ON i.Batch=b.Id
            WHERE i.Data LIKE '%Uncheck%'
            """, c =>
        {
            string batch = c(0);
            if (!Guid.TryParseExact(batch, "N", out _) ||
                !DateTime.TryParseExact(c(1), "yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture, DateTimeStyles.None, out var date)) return;
            ImportItem? item;
            try { item = JsonSerializer.Deserialize<ImportItem>(c(2)); }
            catch (JsonException) { return; }
            if (item?.Result is not ("导入" or "替换") || !Guid.TryParseExact(item.Resource, "N", out _)) return;
            string? path = db.Run("SELECT Path FROM Resources WHERE Kind='Image' AND Id=? AND Checksum=?", item.Resource, item.Hash);
            string folder = Join(Uncheck + date.ToString("yyyyMMdd-HHmmss", CultureInfo.InvariantCulture) + "-" + batch[..10], item.Folder);
            if (path == null || Path.GetDirectoryName(path)?.Replace('\\','/') != folder ||
                item.Detail?.EndsWith(" · " + path, StringComparison.Ordinal) != true) return;
            TrackUncheck(db, item.Resource, batch, c(1), path);
        });
    }

    // An explicit move or rename retires ownership even if the same path is reused later.
    private static void RetireUncheck(Sqlite db, string source, Guid? image)
    {
        if (!Inside(source, "images/Uncheck") ||
            db.Run("SELECT 1 FROM sqlite_master WHERE type='table' AND name='UncheckItems'") == null) return;
        if (image is Guid id)
        {
            db.Run("DELETE FROM UncheckItems WHERE Id=?", id.ToString("N"));
            return;
        }
        string prefix = source.Replace('/', Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
        db.Run("DELETE FROM UncheckItems WHERE substr(Path,1,length(?))=? COLLATE NOCASE", prefix, prefix);
        db.Run("DELETE FROM UncheckFolders WHERE Path=? OR substr(Path,1,length(?))=? COLLATE NOCASE",
            source, source + "/", source + "/");
    }

    private record ManagedImage(ImageResource Image, DateTime Created, string Group, string Subfolder);

    private static List<ManagedImage> ManagedImages(Sqlite db)
    {
        List<ManagedImage> items = [];
        db.Query("""
            SELECT r.Id,r.Checksum,r.Path,i.PixelWidth,i.PixelHeight,r.Name,u.Created
            FROM UncheckItems u JOIN Resources r ON r.Id=u.Id AND r.Path=u.Path
            JOIN Images i ON i.Id=r.Id WHERE r.Kind='Image' ORDER BY u.Created,u.rowid
            """, c =>
        {
            string folder = Path.GetDirectoryName(c(2))!.Replace('\\','/');
            if (!folder.StartsWith(Uncheck, StringComparison.Ordinal) ||
                !DateTime.TryParseExact(c(6), "yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture, DateTimeStyles.None, out var created)) return;
            var parts = folder[Uncheck.Length..].Split('/', 2);
            items.Add(new(ReadImage(c), created, parts[0], parts.Length == 1 ? "" : parts[1]));
        });
        return items;
    }

    internal bool ReachedThreshold(int limit)
    {
        string path = LibraryRoot.Managed(root, "images/Uncheck");
        return Directory.Exists(path) && Directory.EnumerateDirectories(path).Take(limit).Count() >= limit;
    }

    internal OrganizeResult Organize(DateTime now, string trigger, CancellationToken token, int limit = BatchLimit, int retries = 0, Action? retry = null)
    {
        var result = new OrganizeResult(0, 0, []);
        string directoryRoot = LibraryRoot.Managed(root, "images/Uncheck");
        if (token.IsCancellationRequested || !File.Exists(_path) || !Directory.Exists(directoryRoot)) return result;
        if (trigger == "数量" && Directory.EnumerateDirectories(directoryRoot).Take(limit).Count() < limit) return result;
        using var db = Open();
        db.Run("BEGIN IMMEDIATE");
        EnsureUncheck(db);
        EnsureCatalog(db);
        var items = ManagedImages(db);
        db.Run("COMMIT");
        bool early = items.Select(i => i.Group).Distinct().Where(group =>
            group.Length == 26 && char.IsAsciiDigit(group[0]) &&
            Directory.Exists(LibraryRoot.Managed(root, Uncheck + group))).Take(limit).Count() >= limit;
        if (trigger == "数量" && !early) return result;
        int moved = 0, pending = 0;
        HashSet<string> cleanup = [];
        foreach (var item in items)
        {
            if (token.IsCancellationRequested) break;
            string group = Bucket(item.Created, now, early);
            if (group == "") { pending++; continue; }
            if (group == item.Group) continue;
            try
            {
                FileRetry.Run(() => MoveUncheck(item, group), retries, token, retry);
                moved++;
                string folder = Join(Uncheck + item.Group, item.Subfolder);
                while (folder.StartsWith(Uncheck, StringComparison.Ordinal))
                {
                    cleanup.Add(folder);
                    folder = folder[..folder.LastIndexOf('/')];
                }
            }
            catch (OperationCanceledException) { break; }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            { result.Errors.Add(item.Image.RelativePath + " · " + ex.Message); }
        }
        foreach (var path in cleanup.OrderByDescending(p => p.Length))
        {
            try
            {
                string directory = LibraryRoot.Managed(root, path);
                if (!Directory.Exists(directory) || Directory.EnumerateFileSystemEntries(directory).Any() ||
                    db.Run("SELECT 1 FROM PinnedFolders WHERE Scope='' AND Path=?", path) != null) continue;
                Directory.Delete(directory, false);
                db.Run("DELETE FROM UncheckFolders WHERE Path=?", path);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            { result.Errors.Add(path + " · " + ex.Message); }
        }
        return result with { Moved = moved, Pending = pending };
    }

    private void MoveUncheck(ManagedImage item, string group)
    {
        using var db = Open();
        db.Run("BEGIN IMMEDIATE");
        string key = item.Image.Id.ToString("N");
        if (ActiveImage(db, item.Image.Id) != item.Image ||
            db.Run("SELECT Path FROM UncheckItems WHERE Id=?", key) != item.Image.RelativePath)
            throw new IOException("资源已变化，未移动。");
        string source = LibraryRoot.ImageFile(root, item.Image.RelativePath);
        VerifyBytes(source, item.Image.Checksum);
        string folder = Uncheck + group;
        var created = new Stack<string>();
        string? moved = null;
        try
        {
            void Prepare(string path)
            {
                string dir = LibraryRoot.Managed(root, path);
                if (Directory.Exists(dir))
                {
                    if (db.Run("SELECT 1 FROM UncheckFolders WHERE Path=?", path) == null)
                        throw new IOException("目标为非托管目录，已跳过。");
                    return;
                }
                Directory.CreateDirectory(dir);
                created.Push(dir);
                db.Run("INSERT OR IGNORE INTO UncheckFolders VALUES(?)", path);
            }
            Prepare(folder);
            foreach (var part in item.Subfolder.Split('/', StringSplitOptions.RemoveEmptyEntries))
            {
                folder = Join(folder, part);
                Prepare(folder);
            }
            string parent = folder.Replace('/', Path.DirectorySeparatorChar);
            string name = AvailableName(item.Image.Caption, FolderNames(db, parent, key));
            string relative = Path.Combine(parent, Path.GetFileName(source));
            string target = LibraryRoot.ImageFile(root, relative);
            for (int n = 2; Path.Exists(target) || db.Run("SELECT 1 FROM Resources WHERE Kind='Image' AND Path=? COLLATE NOCASE", relative) != null; n++)
            {
                relative = Path.Combine(parent, $"{key}-{item.Image.Checksum}~{n}{item.Image.Extension}");
                target = LibraryRoot.ImageFile(root, relative);
            }
            if (name != item.Image.Caption)
                db.Run("UPDATE ProjectImages SET Alias=? WHERE ResourceId=? AND Alias=''", item.Image.Caption, key);
            File.Move(source, target);
            moved = target;
            VerifyBytes(target, item.Image.Checksum);
            db.Run("UPDATE Resources SET Path=?,Name=? WHERE Id=?", relative, name, key);
            db.Run("UPDATE UncheckItems SET Path=? WHERE Id=?", relative, key);
            db.Run("COMMIT");
        }
        catch
        {
            if (moved != null) File.Move(moved, source);
            foreach (string dir in created)
                if (!Directory.EnumerateFileSystemEntries(dir).Any()) Directory.Delete(dir, false);
            throw;
        }
    }
}
