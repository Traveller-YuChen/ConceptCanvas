using ConceptCanvas.CanvasEditor;
using System.IO;

namespace ConceptCanvas.ResourceManagement;

internal sealed partial class ResourceStore(string root)
{
    private readonly string _path = LibraryRoot.Index(root);

    private Sqlite Open()
    {
        LibraryRoot.Check(root);
        Directory.CreateDirectory(Path.GetDirectoryName(_path)!);
        var db = new Sqlite(_path);
        try
        {
            var version = db.Run("PRAGMA user_version");
            if (version == "1") return db;
            if (version != "0") throw new IOException("资源库版本过高，无法写入。");
            db.Run("BEGIN IMMEDIATE");
            if (db.Run("PRAGMA user_version") == "1") { db.Run("COMMIT"); return db; }
            // Version 0 used a UNIQUE checksum. Keep every old id, path and canvas reference.
            bool legacy = db.Run("SELECT name FROM sqlite_master WHERE type='table' AND name='Resources'") != null;
            if (legacy) db.Run("ALTER TABLE Resources RENAME TO LegacyResources");
            db.Run("CREATE TABLE Resources(Id TEXT PRIMARY KEY, Kind TEXT, Path TEXT, Checksum TEXT, Name TEXT)");
            if (legacy)
            {
                db.Run("INSERT INTO Resources(Id, Kind, Path, Checksum) SELECT Id, Kind, Path, Checksum FROM LegacyResources ORDER BY rowid");
                db.Run("DROP TABLE LegacyResources");
            }
            db.Run("CREATE INDEX ByChecksum ON Resources(Checksum)");
            db.Run("CREATE TABLE Projects(Id TEXT PRIMARY KEY, Root TEXT UNIQUE NOT NULL)");
            db.Run("""
                CREATE TABLE ProjectImages(ProjectId TEXT, ResourceId TEXT, Folder TEXT, Alias TEXT,
                    PRIMARY KEY(ProjectId, ResourceId, Folder))
                """);
            db.Run("CREATE TABLE IF NOT EXISTS Images(Id TEXT PRIMARY KEY, PixelWidth INTEGER, PixelHeight INTEGER)");
            db.Run("CREATE TABLE IF NOT EXISTS Canvases(Id TEXT PRIMARY KEY, Path TEXT)");
            db.Run("""
                CREATE TABLE IF NOT EXISTS Refs(CanvasId TEXT, ElementType TEXT, ElementId TEXT, ResourceId TEXT,
                    PRIMARY KEY(CanvasId, ElementType, ElementId))
                """);
            db.Run("PRAGMA user_version=1");
            db.Run("COMMIT");
            return db;
        }
        catch { db.Dispose(); throw; }
    }

    private static string ProjectKey(string path) =>
        Path.TrimEndingDirectorySeparator(Path.GetFullPath(path)).ToUpperInvariant();

    internal void Link(string project, Guid resource, string folder = "", string? alias = "", bool edit = false)
    {
        folder = folder.Trim().Replace('\\', '/').Trim('/');
        if (folder.Length > 0 && folder.Split('/').Any(part => string.IsNullOrWhiteSpace(part) ||
            part is "." or ".." || part.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0))
            throw new IOException("请使用有效的虚拟路径，例如 人物/主角。");
        using var db = Open();
        db.Run("BEGIN IMMEDIATE");
        string id = resource.ToString("N"), key = ProjectKey(project);
        if (db.Run("SELECT Id FROM Images WHERE Id=?", id) == null) throw new IOException("图片尚未入库。");
        db.Run("INSERT OR IGNORE INTO Projects VALUES(?,?)", Guid.NewGuid().ToString("N"), key);
        string projectId = db.Run("SELECT Id FROM Projects WHERE Root=?", key)!;
        EnsureFolders(db);
        Remember(db, projectId, folder);
        if (edit)
            db.Run("UPDATE ProjectImages SET Alias=? WHERE ProjectId=? AND ResourceId=? AND Folder=?",
                alias?.Trim() ?? "", projectId, id, folder);
        else
        {
            db.Run("INSERT OR IGNORE INTO ProjectImages VALUES(?,?,?,?)", projectId, id, folder, alias?.Trim() ?? "");
            if (alias != null && db.Run("SELECT changes()") == "0")
                throw new IOException("该位置已有引用。请在项目资源中右键编辑别名。");
        }
        db.Run("COMMIT");
    }

    internal void Unlink(string project, Guid resource, string folder) => UnlinkMany(project,[(resource,folder)]);

    internal void UnlinkImages(string project,ImageResource[] images) =>
        UnlinkMany(project,images.Select(i => (i.Id,i.Folder)));

    private void UnlinkMany(string project,IEnumerable<(Guid,string)> links)
    {
        using var db = Open();
        db.Run("BEGIN IMMEDIATE");
        EnsureCatalog(db);
        var pid = ProjectId(db, project);
        foreach (var (resource,folder) in links)
        {
            db.Run("DELETE FROM Annotations WHERE Scope=? AND Id=? AND Folder=?", pid, resource.ToString("N"), folder);
            db.Run("DELETE FROM ProjectImages WHERE ProjectId=? AND ResourceId=? AND Folder=?", pid, resource.ToString("N"), folder);
        }
        db.Run("COMMIT");
    }

    internal List<ImageResource> ListImages(string? project = null)
    {
        var images = new List<ImageResource>();
        if (!File.Exists(_path)) return images;
        using var db = Open();
        string scope = project == null ? "" : ProjectKey(project);
        db.Query("""
            SELECT r.Id, r.Checksum, r.Path, i.PixelWidth, i.PixelHeight, r.Name, p.Folder, p.Alias
            FROM Resources r JOIN Images i ON r.Id=i.Id
            LEFT JOIN ProjectImages p ON p.ResourceId=r.Id AND p.ProjectId=(SELECT Id FROM Projects WHERE Root=?)
            WHERE r.Kind='Image' AND (?='' OR p.ResourceId IS NOT NULL) ORDER BY r.rowid DESC, p.Folder
            """, col => images.Add(ReadImage(col) with { Folder = col(6), Alias = col(7) }), scope, scope);
        return images;
    }

    private static ImageResource ReadImage(Func<int,string> col) =>
        new(Guid.Parse(col(0)), col(1), Path.GetExtension(col(2)), int.Parse(col(3)), int.Parse(col(4)),
            col(2), col(5));

    // Redirect rows retain an old ID. Path stores the current target ID, always one hop.
    private static string ResolveId(Sqlite db, string id) =>
        db.Run("SELECT Path FROM Resources WHERE Id=? AND Kind='Redirect'", id) ?? id;

    internal Guid[] RedirectsTo(Guid id)
    {
        using var db = Open();
        List<Guid> ids = [];
        db.Query("SELECT Id FROM Resources WHERE Kind='Redirect' AND Path=?", c => ids.Add(Guid.Parse(c(0))), id.ToString("N"));
        return ids.ToArray();
    }

    internal ImageResource? Find(Guid id) => Lookup("r.Id", id.ToString("N"));
    internal bool IsDeleted(Guid id)
    {
        if (!File.Exists(_path)) return false;
        using var db = Open();
        return db.Run("SELECT 1 FROM Resources WHERE Id=? AND Kind='Deleted'", ResolveId(db, id.ToString("N"))) != null;
    }

    internal ImageResource? ByContent(string hash, string? directory = null) => Lookup("r.Checksum", hash, directory);

    private ImageResource? Lookup(string field, string key, string? directory = null)
    {
        if (!File.Exists(_path)) return null;
        using var db = Open();
        if (field == "r.Id") key = ResolveId(db, key);
        ImageResource? result = null;
        db.Query($"""
            SELECT r.Id, r.Checksum, r.Path, i.PixelWidth, i.PixelHeight, r.Name
            FROM Resources r JOIN Images i ON r.Id=i.Id
            WHERE {field}=? AND r.Kind='Image' ORDER BY r.rowid
            """, col =>
        {
            if (result == null && (directory == null || Path.GetDirectoryName(col(2)) == directory))
                result = ReadImage(col);
        }, key);
        return result;
    }

    internal void Register(ImageResource image)
    {
        using var db = Open();
        db.Run("BEGIN IMMEDIATE");
        string id = image.Id.ToString("N");
        if (db.Run("SELECT 1 FROM Resources WHERE Id=? AND Kind!='Image'", id) != null)
            throw new IOException("原 ID 已转发或移入回收站，请刷新。");
        string? existing = db.Run("SELECT Checksum FROM Resources WHERE Id=?", id);
        if (existing != null && existing != image.Checksum) throw new IOException("资源标识冲突。");
        db.Run("INSERT OR IGNORE INTO Resources VALUES(?,'Image',?,?,?)", id, image.RelativePath, image.Checksum, image.Name);
        db.Run("INSERT OR REPLACE INTO Images VALUES(?,?,?)", id, image.Width.ToString(), image.Height.ToString());
        db.Run("COMMIT");
    }

    // 工作区移动只改已保存的路径。打开标签中的图片增删仍由下次保存提交。
    internal void RelocateCanvases(string source, string destination, bool folder)
    {
        if (!File.Exists(_path)) return;
        using var db = Open();
        db.Run("BEGIN IMMEDIATE");
        var changes = new List<(string Id, string Path)>();
        string prefix = Path.TrimEndingDirectorySeparator(source) + Path.DirectorySeparatorChar;
        // 使用 Windows 路径比较，避免 SQLite NOCASE 对非 ASCII 大小写的限制。
        db.Query("SELECT Id, Path FROM Canvases", row =>
        {
            string path = row(1);
            if (folder && path.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
                changes.Add((row(0), Path.Combine(destination, path[prefix.Length..])));
            else if (!folder && string.Equals(path, source, StringComparison.OrdinalIgnoreCase))
                changes.Add((row(0), destination));
        });
        foreach (var change in changes)
            db.Run("UPDATE Canvases SET Path=? WHERE Id=?", change.Path, change.Id);
        db.Run("COMMIT");
    }

    // An externally copied file may still have the original CanvasId. Fork on its next save.
    internal Guid Index(Guid canvasId, string path, IEnumerable<CanvasElement> elements, bool opening)
    {
        var images = elements.OfType<CanvasImage>().ToArray();
        if (images.Length == 0 && !File.Exists(_path)) return canvasId;
        using var db = Open();
        db.Run("BEGIN IMMEDIATE");
        string id = canvasId.ToString("N");
        string? known = db.Run("SELECT Path FROM Canvases WHERE Id=?", id);
        if (opening && known != null && !string.Equals(known, path, StringComparison.OrdinalIgnoreCase)
            && File.Exists(known)) return Guid.NewGuid();
        db.Run("DELETE FROM Refs WHERE CanvasId=?", id);
        db.Run("DELETE FROM Refs WHERE CanvasId IN (SELECT Id FROM Canvases WHERE Path=? COLLATE NOCASE)", path);
        db.Run("DELETE FROM Canvases WHERE Path=? COLLATE NOCASE", path);
        if (images.Length > 0)
            db.Run("INSERT OR REPLACE INTO Canvases VALUES(?,?)", id, path);
        else
            db.Run("DELETE FROM Canvases WHERE Id=?", id);
        foreach (var image in images)
            db.Run("INSERT INTO Refs VALUES(?,'Image',?,?)", id, image.Id.ToString("N"), ResolveId(db, image.ResourceId.ToString("N")));
        db.Run("COMMIT");
        return canvasId;
    }
}
