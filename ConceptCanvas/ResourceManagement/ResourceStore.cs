using ConceptCanvas.CanvasEditor;
using System.IO;

namespace ConceptCanvas.ResourceManagement;

internal sealed class ResourceStore(string root)
{
    private readonly string _path = Path.Combine(root, "resources.db");

    private Sqlite Open()
    {
        Directory.CreateDirectory(root);
        var db = new Sqlite(_path);
        try
        {
            db.Run("CREATE TABLE IF NOT EXISTS Resources(Id TEXT PRIMARY KEY, Kind TEXT, Path TEXT, Checksum TEXT UNIQUE)");
            db.Run("CREATE TABLE IF NOT EXISTS Images(Id TEXT PRIMARY KEY, PixelWidth INTEGER, PixelHeight INTEGER)");
            db.Run("CREATE TABLE IF NOT EXISTS Canvases(Id TEXT PRIMARY KEY, Path TEXT)");
            db.Run("""
                CREATE TABLE IF NOT EXISTS Refs(CanvasId TEXT, ElementType TEXT, ElementId TEXT, ResourceId TEXT,
                    PRIMARY KEY(CanvasId, ElementType, ElementId))
                """);
            return db;
        }
        catch { db.Dispose(); throw; }
    }

    internal string? ImagePath(Guid id)
    {
        if (!File.Exists(_path)) return null;
        using var db = new Sqlite(_path);
        return db.Run("SELECT Path FROM Resources WHERE Id=? AND Kind='Image'", id.ToString("N"));
    }

    internal void Register(ImageResource image)
    {
        using var db = Open();
        db.Run("BEGIN IMMEDIATE");
        string id = image.Id.ToString("N");
        string? existing = db.Run("SELECT Checksum FROM Resources WHERE Id=?", id);
        if (existing != null && existing != image.Checksum) throw new IOException("资源标识冲突。");
        db.Run("INSERT OR REPLACE INTO Resources VALUES(?,'Image',?,?)", id, image.RelativePath, image.Checksum);
        db.Run("INSERT OR REPLACE INTO Images VALUES(?,?,?)", id, image.Width.ToString(), image.Height.ToString());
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
            db.Run("INSERT INTO Refs VALUES(?,'Image',?,?)", id, image.Id.ToString("N"), image.ResourceId.ToString("N"));
        db.Run("COMMIT");
        return canvasId;
    }
}
