using System.IO;

namespace ConceptCanvas.ResourceManagement;

internal sealed record Annotation(string[] Tags, string Note)
{
    internal static readonly Annotation Empty = new([], "");

    internal static Annotation Parse(string text, string note)
    {
        var tags = text.Split([',', '，', ';', '；', '\n'], StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries)
            .Select(tag => string.Join("/", tag.Split('/').Select(p => p.Trim())))
            .Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
        if (tags.Any(tag => tag.Length > 128 || tag.Split('/').Length > 16 || tag.Split('/').Any(string.IsNullOrWhiteSpace)))
            throw new IOException("请用 / 分隔非空层级，每个标签最多 16 层、128 个字符。");
        return new(tags, note);
    }
}

internal sealed class ResourceCatalog
{
    internal Dictionary<(Guid Id, string? Folder), Annotation> Notes { get; } = [];
    internal HashSet<(bool Project, string Path)> Pins { get; } = [];
    internal Dictionary<Guid, (int Canvases, int Uses)> Usage { get; } = [];
    internal List<Guid> Recent { get; } = [];
    internal Annotation Get(Guid id, string? folder) => Notes.GetValueOrDefault((id, folder), Annotation.Empty);

    internal bool Matches(Guid id, string? folder, IEnumerable<string> filters)
    {
        var tags = Get(id, null).Tags.AsEnumerable();
        if (folder != null) tags = tags.Concat(Get(id, folder).Tags);
        return filters.All(filter => tags.Any(t => t.Equals(filter, StringComparison.OrdinalIgnoreCase)
            || t.StartsWith(filter + "/", StringComparison.OrdinalIgnoreCase)));
    }
}

internal sealed partial class ResourceStore
{
    private static void EnsureCatalog(Sqlite db)
    {
        db.Run("""
            CREATE TABLE IF NOT EXISTS Annotations(Scope TEXT, Folder TEXT, Id TEXT, Tags TEXT, Note TEXT,
                PRIMARY KEY(Scope,Folder,Id))
            """);
        db.Run("CREATE TABLE IF NOT EXISTS PinnedFolders(Scope TEXT, Path TEXT, PRIMARY KEY(Scope,Path))");
        db.Run("CREATE TABLE IF NOT EXISTS RecentImages(Id TEXT PRIMARY KEY)");
    }

    internal ResourceCatalog Catalog(string? project)
    {
        var result = new ResourceCatalog();
        if (!File.Exists(_path)) return result;
        using var db = Open();
        EnsureCatalog(db);
        var scope = project == null ? "" : db.Run("SELECT Id FROM Projects WHERE Root=?", ProjectKey(project)) ?? "";
        db.Query("SELECT Scope,Folder,Id,Tags,Note FROM Annotations WHERE Scope='' OR Scope=?", col =>
            result.Notes[(Guid.Parse(col(2)), col(0) == "" ? null : col(1))] =
                new(col(3).Split('\n', StringSplitOptions.RemoveEmptyEntries), col(4)), scope);
        db.Query("SELECT Scope,Path FROM PinnedFolders WHERE Scope='' OR Scope=?", col =>
            result.Pins.Add((col(0) != "", col(1))), scope);
        db.Query("SELECT Id FROM RecentImages ORDER BY rowid DESC LIMIT 24", col => result.Recent.Add(Guid.Parse(col(0))));
        db.Query("SELECT ResourceId,COUNT(DISTINCT CanvasId),COUNT(*) FROM Refs GROUP BY ResourceId",
            c => { if (Guid.TryParse(c(0),out var id)) result.Usage[id] = (int.Parse(c(1)), int.Parse(c(2))); });
        return result;
    }

    internal void Annotate(string? project, ImageResource image, Annotation value)
    {
        using var db = Open();
        db.Run("BEGIN IMMEDIATE");
        EnsureCatalog(db);
        string scope = project == null ? "" : ProjectId(db, project);
        string id = image.Id.ToString("N"), folder = project == null ? "" : image.Folder;
        if (db.Run("SELECT 1 FROM Images WHERE Id=?", id) == null || project != null &&
            db.Run("SELECT 1 FROM ProjectImages WHERE ProjectId=? AND ResourceId=? AND Folder=?", scope, id, folder) == null)
            throw new IOException("资源或项目引用已变更，请刷新。");
        db.Run("DELETE FROM Annotations WHERE Scope=? AND Folder=? AND Id=?", scope, folder, id);
        if (value.Tags.Length != 0 || value.Note.Length != 0)
            db.Run("INSERT INTO Annotations VALUES(?,?,?,?,?)", scope, folder, id, string.Join("\n", value.Tags), value.Note);
        db.Run("COMMIT");
    }

    internal void Pin(string? project, string path, bool pinned)
    {
        using var db = Open();
        db.Run("BEGIN IMMEDIATE");
        EnsureCatalog(db);
        var scope = project == null ? "" : ProjectId(db, project);
        db.Run(pinned ? "INSERT OR IGNORE INTO PinnedFolders VALUES(?,?)" :
            "DELETE FROM PinnedFolders WHERE Scope=? AND Path=?", scope, path);
        db.Run("COMMIT");
    }

    internal void RecordUse(Guid resource)
    {
        using var db = Open();
        db.Run("BEGIN IMMEDIATE");
        EnsureCatalog(db);
        db.Run("INSERT OR REPLACE INTO RecentImages VALUES(?)", ResolveId(db, resource.ToString("N")));
        db.Run("DELETE FROM RecentImages WHERE rowid NOT IN (SELECT rowid FROM RecentImages ORDER BY rowid DESC LIMIT 24)");
        db.Run("COMMIT");
    }

    internal string Describe(ImageResource image)
    {
        var info = new FileInfo(LibraryRoot.ImageFile(root, image.RelativePath));
        using var db = Open();
        string id = image.Id.ToString("N");
        var canvas = db.Run("SELECT COUNT(DISTINCT CanvasId) FROM Refs WHERE ResourceId=?", id);
        var uses = db.Run("SELECT COUNT(*) FROM Refs WHERE ResourceId=?", id);
        var links = db.Run("SELECT COUNT(*) FROM ProjectImages WHERE ResourceId=?", id);
        string file = info.Exists ? $"{info.Length:N0} 字节  ·  {info.LastWriteTime:yyyy-MM-dd HH:mm}" : "文件缺失";
        return $"{image.Extension.TrimStart('.').ToUpperInvariant()}  ·  {image.Width} × {image.Height}\n{file}\n已知引用  ·  {canvas} 个画布 / {uses} 次放置，{links} 处项目引用";
    }

    private static void TransferNotes(Sqlite db, string pid, string destinationId, string source, string next, bool copy, string? id = null)
    {
        EnsureCatalog(db);
        db.Run("""
            INSERT INTO Annotations SELECT ?,?,Id,Tags,Note FROM Annotations
            WHERE Scope=? AND Folder=? AND (?='' OR Id=?)
            """, destinationId, next, pid, source, id ?? "", id ?? "");
        if (!copy)
            db.Run("DELETE FROM Annotations WHERE Scope=? AND Folder=? AND (?='' OR Id=?)",
                pid, source, id ?? "", id ?? "");
    }

    private static void MovePins(Sqlite db, string scope, string source, string next, string? destinationId = null)
    {
        EnsureCatalog(db);
        var pins = new List<string>();
        db.Query("SELECT Path FROM PinnedFolders WHERE Scope=?", col =>
        {
            if (Inside(col(0), source)) pins.Add(col(0));
        }, scope);
        foreach (var pin in pins)
            db.Run("UPDATE OR REPLACE PinnedFolders SET Scope=?,Path=? WHERE Scope=? AND Path=?", destinationId ?? scope, next + pin[source.Length..], scope, pin);
    }
}
