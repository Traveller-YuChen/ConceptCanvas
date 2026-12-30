using System.IO;
using System.Text.Json;

namespace ConceptCanvas.ResourceManagement;

internal sealed partial class ResourceStore
{
    private static void EnsureImports(Sqlite db)
    {
        db.Run("CREATE TABLE IF NOT EXISTS ImportBatches(Id TEXT PRIMARY KEY, Created TEXT, Target TEXT, State TEXT)");
        db.Run("CREATE TABLE IF NOT EXISTS ImportItems(Batch TEXT, Position INTEGER, Data TEXT, PRIMARY KEY(Batch,Position))");
        db.Run("CREATE TABLE IF NOT EXISTS ImportSummaries(Batch TEXT PRIMARY KEY, Summary TEXT, HasMatches INTEGER)");
        db.Run("CREATE TABLE IF NOT EXISTS OldImages(Backup TEXT PRIMARY KEY, Batch TEXT, Original TEXT, Created TEXT)");
    }

    internal void BeginImport(ImportBatch batch)
    {
        using var db = Open();
        EnsureImports(db);
        db.Run("BEGIN IMMEDIATE");
        db.Run("INSERT INTO ImportBatches VALUES(?,?,?,?)", batch.Id, batch.Created, batch.Target, "未完成");
        for (int i = 0; i < batch.Items.Count; i++) Log(db, batch, i);
        db.Run("COMMIT");
    }

    private static void Log(Sqlite db, ImportBatch batch, int index) =>
        db.Run("INSERT OR REPLACE INTO ImportItems VALUES(?,?,?)", batch.Id, index.ToString(), JsonSerializer.Serialize(batch.Items[index]));

    internal void SaveImport(ImportBatch batch, int index)
    {
        using var db = Open();
        if (index >= 0) Log(db, batch, index);
        else
        {
            db.Run("BEGIN IMMEDIATE");
            db.Run("UPDATE ImportBatches SET State=? WHERE Id=?", batch.State, batch.Id);
            db.Run("INSERT OR REPLACE INTO ImportSummaries VALUES(?,?,?)", batch.Id, batch.Summary,
                batch.Items.Any(i => i.Match.Length != 0) ? "1" : "0");
            db.Run("COMMIT");
        }
    }

    internal record BatchHeader(string Id, string Target, string Summary, bool HasMatches)
    {
        public override string ToString() => Summary;
    }

    internal List<BatchHeader> History(bool findDuplicates = false)
    {
        List<BatchHeader> result = [];
        if (!File.Exists(_path)) return result;
        using var db = Open();
        EnsureImports(db);
        // Only older batches lack a summary. Probe their serialized Match field only in duplicate mode.
        db.Query("""
            SELECT b.Id,b.Target,COALESCE(s.Summary,b.Created || ' · ' || b.State),
                   COALESCE(s.HasMatches,CASE WHEN ?='1' THEN EXISTS(
                       SELECT 1 FROM ImportItems i WHERE i.Batch=b.Id AND i.Data GLOB '*"Match":"[0-9a-fA-F]*')
                       ELSE 0 END)
            FROM ImportBatches b LEFT JOIN ImportSummaries s ON s.Batch=b.Id ORDER BY b.rowid DESC
            """, c => result.Add(new(c(0), c(1), c(2), c(3) == "1")), findDuplicates ? "1" : "0");
        return result;
    }

    internal List<ImportItem> ReadItems(string batch)
    {
        using var db = Open();
        return ReadItems(db, batch);
    }

    private static List<ImportItem> ReadItems(Sqlite db, string batch)
    {
        List<ImportItem> items = [];
        db.Query("SELECT Data FROM ImportItems WHERE Batch=? ORDER BY Position",
            c => items.Add(JsonSerializer.Deserialize<ImportItem>(c(0))!), batch);
        return items;
    }

    internal void CommitImport(ImportBatch batch, int index, Stream input, ImageResource image, bool reuse,
        ImageResource? conflict, string? project, string folder, string alias, bool automaticStorage)
    {
        using var db = Open();
        db.Run("BEGIN IMMEDIATE");
        string id = image.Id.ToString("N");
        string? backup = null, original = null;
        StagedImage? staged = null;
        try
        {
            if (reuse)
            {
                if (db.Run("SELECT Checksum FROM Resources WHERE Id=?", id) != image.Checksum ||
                    !File.Exists(LibraryRoot.ImageFile(root, image.RelativePath))) throw new IOException("复用目标已变化或缺失。");
            }
            else
            {
                string target = LibraryRoot.ImageFile(root, image.RelativePath);
                Directory.CreateDirectory(Path.GetDirectoryName(target)!);
                staged = StagedImage.Write(root, input);
                if (project == null && conflict != null)
                {
                    if (db.Run("SELECT Path FROM Resources WHERE Id=? AND Checksum=?", id, conflict.Checksum) != conflict.RelativePath)
                        throw new IOException("原资源已变化，请重新导入。");
                    original = LibraryRoot.ImageFile(root, conflict.RelativePath);
                    string bin = Path.Combine(root, "RecycleBin");
                    Directory.CreateDirectory(bin);
                    LibraryRoot.Check(root);
                    string leaf = Guid.NewGuid().ToString("N") + conflict.Extension;
                    string archived = Path.Combine(bin, leaf);
                    File.Move(original, archived);
                    backup = archived;
                    db.Run("INSERT INTO OldImages VALUES(?,?,?,?)", leaf, batch.Id, JsonSerializer.Serialize(conflict), batch.Created);
                    db.Run("UPDATE Resources SET Path=?,Checksum=?,Name=? WHERE Id=?", image.RelativePath, image.Checksum, image.Name, id);
                }
                else db.Run("INSERT INTO Resources VALUES(?,'Image',?,?,?)", id, image.RelativePath, image.Checksum, image.Name);
                staged.Publish(target);
                db.Run("INSERT OR REPLACE INTO Images VALUES(?,?,?)", id, image.Width.ToString(), image.Height.ToString());
            }
            if (project != null)
            {
                string pid = ProjectId(db, project);
                Remember(db, pid, folder);
                if (conflict != null)
                {
                    string previous = conflict.Id.ToString("N");
                    if (db.Run("SELECT Alias FROM ProjectImages WHERE ProjectId=? AND Folder=? AND ResourceId=?",
                        pid, folder, previous) != conflict.Alias) throw new IOException("目标引用已变化。");
                    EnsureCatalog(db);
                    db.Run("UPDATE Annotations SET Id=? WHERE Scope=? AND Folder=? AND Id=?", id, pid, folder, previous);
                    db.Run("UPDATE ProjectImages SET ResourceId=?,Alias=? WHERE ProjectId=? AND Folder=? AND ResourceId=?",
                        id, alias, pid, folder, previous);
                }
                else db.Run("INSERT INTO ProjectImages VALUES(?,?,?,?)", pid, id, folder, alias);
            }
            if (automaticStorage && !reuse)
            {
                EnsureUncheck(db);
                TrackUncheck(db, id, batch.Id, batch.Created, image.RelativePath);
            }
            Log(db, batch, index);
            db.Run("COMMIT");
            staged?.Commit();
        }
        catch
        {
            try { staged?.Dispose(); }
            finally { if (backup != null) File.Move(backup, original!); }
            throw;
        }
    }
}
