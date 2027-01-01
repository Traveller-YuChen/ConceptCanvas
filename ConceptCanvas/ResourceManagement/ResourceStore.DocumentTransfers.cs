using System.IO;

namespace ConceptCanvas.ResourceManagement;

internal sealed partial class ResourceStore
{
    internal Document TransferDocument(Document doc, string? sourceProject, string? targetProject,
        string folder, bool copy, string? rename = null)
    {
        CheckFolder(folder);
        if (!copy && (sourceProject == null) != (targetProject == null))
            throw new IOException("全局库和项目库之间只能复制。");
        using var db = Open();
        db.Run("BEGIN IMMEDIATE");
        string? origin = sourceProject == null ? null : ProjectId(db,sourceProject);
        string? target = targetProject == null ? null : ProjectId(db,targetProject);
        if (!Documents(db,origin).Contains(doc)) throw new IOException("文档已变化，请重新选择。");
        string name = rename ?? doc.Name;
        LibraryRoot.ValidateName(name);
        if (!Path.GetExtension(name).Equals(Path.GetExtension(doc.Relative),StringComparison.OrdinalIgnoreCase))
            throw new IOException("重命名时请保留文档扩展名。");
        var rows = Documents(db,target).Where(d => (d.Folder ?? d.Directory).Equals(folder,StringComparison.OrdinalIgnoreCase))
            .Where(d => copy || origin != target || d != doc).ToList();
        var names = rows.Select(d => d.Name).ToHashSet(StringComparer.OrdinalIgnoreCase);
        if (copy) name = AvailableName(name,names);
        if (names.Contains(name)) throw new IOException("目标目录已有同名文档。");
        string source = DocumentPath(root,doc.Relative);
        if (!File.Exists(source)) throw new IOException("文档原件已缺失。");
        if (target != null)
        {
            if (rows.Any(d => d.Id == doc.Id)) throw new IOException("该项目目录已有此引用。");
            if (!copy)
                db.Run("DELETE FROM DocumentLinks WHERE ProjectId=? AND Folder=? AND Doc=?",origin!,doc.Folder!,doc.Id);
            Remember(db,target,folder);
            var alias = name == Path.GetFileName(doc.Relative) ? "" : name;
            db.Run("INSERT INTO DocumentLinks(ProjectId,Folder,Doc,Alias) VALUES(?,?,?,?)",target,folder,doc.Id,alias);
            db.Run("COMMIT");
            return new(doc.Id,doc.Relative,folder,alias);
        }
        string relative = Join(folder,name);
        if (!copy && relative == doc.Relative) return doc;
        string id = copy ? Guid.NewGuid().ToString("N") : doc.Id;
        string destination = DocumentPath(root,relative);
        if (copy)
        {
            db.Run("INSERT INTO Documents(Id,Path) VALUES(?,?)",id,relative);
            File.Copy(source,destination);
        }
        else
        {
            db.Run("UPDATE Documents SET Path=? WHERE Id=?",relative,doc.Id);
            File.Move(source,destination);
        }
        try { db.Run("COMMIT"); }
        catch
        {
            if (copy) File.Delete(destination);
            else File.Move(destination,source);
            throw;
        }
        return new(id,relative);
    }
}
