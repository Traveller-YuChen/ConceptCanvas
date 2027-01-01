using System.IO;

namespace ConceptCanvas.ResourceManagement;

internal sealed partial class ResourceStore
{
    internal record Document(string Id, string Relative, string? Folder = null, string Alias = "")
    {
        internal string Name => Alias.Length == 0 ? Path.GetFileName(Relative) : Alias;
        internal string Directory => Path.GetDirectoryName(Relative)!.Replace('\\','/');
    }

    private static void EnsureDocuments(Sqlite db)
    {
        db.Run("CREATE TABLE IF NOT EXISTS Documents(Id TEXT PRIMARY KEY, Path TEXT NOT NULL, Backup TEXT, Removed TEXT)");
        db.Run("CREATE TABLE IF NOT EXISTS DocumentLinks(ProjectId TEXT,Folder TEXT,Doc TEXT,Alias TEXT NOT NULL DEFAULT '',PRIMARY KEY(ProjectId,Folder,Doc))");
        if (db.Run("SELECT 1 FROM pragma_table_info('DocumentLinks') WHERE name='Alias'") == null)
            db.Run("ALTER TABLE DocumentLinks ADD COLUMN Alias TEXT NOT NULL DEFAULT ''");
    }

    private static string DocumentPath(string root, string relative)
    {
        if (!relative.StartsWith("images/",StringComparison.Ordinal) || relative.EndsWith('/'))
            throw new IOException("文档路径或类型无效。");
        return LibraryRoot.Managed(root,relative);
    }

    internal string ResolveDocument(Document doc)
    {
        using var db = Open();
        if (db.Run("SELECT Path FROM Documents WHERE Id=? AND Backup IS NULL",doc.Id) != doc.Relative)
            throw new IOException("文档位置已改变，请刷新。");
        return DocumentPath(root,doc.Relative);
    }

    internal Document CreateDocument(string? project, string folder, string name)
    {
        LibraryRoot.ValidateName(name);
        CheckFolder(folder);
        string parent = project == null ? folder : Join("images",folder);
        string relative = Join(parent,name);
        string target = DocumentPath(root,relative);
        using var db = Open();
        db.Run("BEGIN IMMEDIATE");
        EnsureDocuments(db);
        string id = Guid.NewGuid().ToString("N");
        if (db.Run("SELECT 1 FROM Documents WHERE Path=? COLLATE NOCASE AND Backup IS NULL",relative) != null ||
            Path.Exists(target)) throw new IOException("全局目录已有同名文件，请换一个名称。");
        if (project != null)
        {
            string pid = ProjectId(db,project);
            if (Documents(db,pid).Any(d => d.Folder == folder && d.Name.Equals(name,StringComparison.OrdinalIgnoreCase)))
                throw new IOException("项目中已有同名文档。");
            Remember(db,pid,folder);
            db.Run("INSERT INTO DocumentLinks(ProjectId,Folder,Doc) VALUES(?,?,?)",pid,folder,id);
        }
        db.Run("INSERT INTO Documents(Id,Path) VALUES(?,?)",id,relative);
        Directory.CreateDirectory(Path.GetDirectoryName(target)!);
        using (new FileStream(target,FileMode.CreateNew,FileAccess.Write,FileShare.None)) { }
        try { db.Run("COMMIT"); }
        catch { if (new FileInfo(target).Length == 0) File.Delete(target); throw; }
        return new(id,relative,project == null ? null : folder);
    }

    private static List<Document> Documents(Sqlite db, string? pid)
    {
        EnsureDocuments(db);
        List<Document> rows = [];
        if (pid == null)
            db.Query("SELECT Id,Path FROM Documents WHERE Backup IS NULL ORDER BY rowid DESC",
                c => rows.Add(new(c(0),c(1))));
        else
            db.Query("SELECT d.Id,d.Path,l.Folder,l.Alias FROM DocumentLinks l JOIN Documents d ON d.Id=l.Doc WHERE l.ProjectId=? AND d.Backup IS NULL ORDER BY d.rowid DESC",
                c => rows.Add(new(c(0),c(1),c(2),c(3))), pid);
        return rows;
    }

    internal List<Document> ListDocuments(string? project)
    {
        using var db = Open();
        return Documents(db,project == null ? null : db.Run("SELECT Id FROM Projects WHERE Root=?",ProjectKey(project)) ?? "");
    }

    private string DocumentBackup(string id)
    {
        if (!Guid.TryParseExact(id,"N",out _)) throw new IOException("文档 ID 无效。");
        string path = Path.Combine(LibraryRoot.Bin(root),id+".textbak");
        LibraryRoot.RejectLink(path);
        return path;
    }

    private void ArchiveDocument(Sqlite db,Document doc,Stack<(string Original,string Backup)> moved)
    {
        string path = DocumentPath(root,doc.Relative);
        string backup = DocumentBackup(doc.Id);
        if (db.Run("SELECT Path FROM Documents WHERE Id=? AND Backup IS NULL",doc.Id) != doc.Relative)
            throw new IOException("文档已变化，请刷新。");
        Directory.CreateDirectory(LibraryRoot.Bin(root));
        db.Run("UPDATE Documents SET Backup=?,Removed=? WHERE Id=?",Path.GetFileName(backup),DateTime.Now.ToString("s"),doc.Id);
        File.Move(path,backup);
        moved.Push((path,backup));
    }

    internal void RemoveDocument(Document doc, string? project)
    {
        using var db = Open();
        db.Run("BEGIN IMMEDIATE");
        if (project != null)
        {
            db.Run("DELETE FROM DocumentLinks WHERE ProjectId=(SELECT Id FROM Projects WHERE Root=?) AND Folder=? AND Doc=?",
                ProjectKey(project),doc.Folder!,doc.Id);
            db.Run("COMMIT");
            return;
        }
        var moved = new Stack<(string Original,string Backup)>();
        try { ArchiveDocument(db,doc,moved); db.Run("COMMIT"); }
        catch { UndoArchive(moved); throw; }
    }

    internal void RestoreDocument(Document doc)
    {
        using var db = Open();
        db.Run("BEGIN IMMEDIATE");
        string source = DocumentBackup(doc.Id);
        if (db.Run("SELECT Path FROM Documents WHERE Id=? AND Backup=?",doc.Id,Path.GetFileName(source)) != doc.Relative)
            throw new IOException("备份记录已变化。");
        string path = DocumentPath(root,doc.Relative);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        db.Run("UPDATE Documents SET Backup=NULL,Removed=NULL WHERE Id=?",doc.Id);
        File.Move(source,path);
        try { db.Run("COMMIT"); }
        catch { File.Move(path,source); throw; }
    }

    internal record FolderRemoval(string? Project,string Folder,string[] Paths,Document[] Texts,TrashPlan[] Images,string[] Links,string[]? Pins = null);

    internal FolderRemoval InspectFolder(string? project,string folder)
    {
        CheckFolder(folder);
        if (folder.Length == 0 || project == null && (folder == "images" || LibraryRoot.Reserved(folder)))
            throw new IOException("不能删除根目录或特殊位置。");
        using var db = Open();
        return InspectFolder(db,project,folder);
    }

    private FolderRemoval InspectFolder(Sqlite db,string? project,string folder)
    {
        string? pid = project == null ? null : ProjectId(db,project);
        var texts = Documents(db,pid).Where(d => Inside(d.Folder ?? d.Directory,folder)).OrderBy(d => d.Id).ToArray();
        if (pid != null)
        {
            List<string> links = [];
            db.Query("SELECT ResourceId,Folder,Alias FROM ProjectImages WHERE ProjectId=? ORDER BY Folder,ResourceId",
                c => { if (Inside(c(1),folder)) links.Add(c(0)+"\n"+c(1)+"\n"+c(2)); },pid);
            var paths = VirtualFolders(db,pid).Where(p => Inside(p,folder)).Order().ToArray();
            if (!paths.Contains(folder)) throw new IOException("子库已变化。");
            return new(project,folder,paths,texts,[],links.ToArray());
        }
        if (folder.Equals("images",StringComparison.OrdinalIgnoreCase) || LibraryRoot.Reserved(folder))
            throw new IOException("不能删除根目录或特殊位置。");
        string top = LibraryRoot.Managed(root,folder);
        var images = GlobalItems(db,folder).Select(i => PlanTrash(db,i)).OrderBy(i => i.Image.Id).ToArray();
        var files = images.Select(p => LibraryRoot.ImageFile(root,p.Image.RelativePath))
            .Concat(texts.Select(t => DocumentPath(root,t.Relative))).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var dirs = new List<string> { top };
        for (int i=0;i<dirs.Count;i++)
            foreach (var path in Directory.EnumerateFileSystemEntries(dirs[i]))
            {
                LibraryRoot.RejectLink(path);
                if (Directory.Exists(path)) dirs.Add(path);
                else if (!files.Remove(path)) throw new IOException("目录含未登记文件，请先移出：" + path);
            }
        if (files.Count != 0) throw new IOException("目录中存在缺失文件，请先检查索引。");
        EnsureCatalog(db);
        var pins = new List<string>();
        db.Query("SELECT Path FROM PinnedFolders WHERE Scope='' ORDER BY Path",c =>
            { if (Inside(c(0),folder)) pins.Add(c(0)); });
        return new(null,folder,dirs.OrderBy(p => p.Length).ThenBy(p => p).ToArray(),texts,images,[],pins.ToArray());
    }

    private void CheckRemoval(Sqlite db,FolderRemoval plan)
    {
        var now = InspectFolder(db,plan.Project,plan.Folder);
        if (!now.Texts.SequenceEqual(plan.Texts) || !now.Paths.SequenceEqual(plan.Paths) ||
            !now.Links.SequenceEqual(plan.Links) || !(now.Pins ?? []).SequenceEqual(plan.Pins ?? []) ||
            !now.Images.Select(p => p.Image).SequenceEqual(plan.Images.Select(p => p.Image)))
            throw new IOException("子库内容已变化，请重新确认。");
    }

    internal void RemoveProjectFolder(FolderRemoval plan)
    {
        if (string.IsNullOrEmpty(plan.Project) || plan.Folder.Length == 0) throw new IOException("项目路径无效。");
        using var db = Open();
        db.Run("BEGIN IMMEDIATE");
        EnsureCatalog(db);
        CheckRemoval(db,plan);
        string pid = ProjectId(db,plan.Project);
        foreach (var path in plan.Paths)
        {
            db.Run("DELETE FROM ProjectImages WHERE ProjectId=? AND Folder=?",pid,path);
            db.Run("DELETE FROM DocumentLinks WHERE ProjectId=? AND Folder=?",pid,path);
            db.Run("DELETE FROM ProjectFolders WHERE ProjectId=? AND Path=?",pid,path);
            db.Run("DELETE FROM Annotations WHERE Scope=? AND Folder=?",pid,path);
            db.Run("DELETE FROM PinnedFolders WHERE Scope=? AND Path=?",pid,path);
        }
        db.Run("COMMIT");
    }
}
