using System.IO;
using System.Security.Cryptography;

namespace ConceptCanvas.ResourceManagement;

internal sealed partial class ResourceStore
{
    // The public folder paths use '/' for both trees. Only physical paths reach System.IO.
    private static string Join(string parent, string leaf) => parent.Length == 0 ? leaf : parent + "/" + leaf;
    private static bool Inside(string path, string parent) =>
        path.Equals(parent, StringComparison.OrdinalIgnoreCase) ||
        path.StartsWith(parent + "/", StringComparison.OrdinalIgnoreCase);

    private static void CheckFolder(string folder)
    {
        if (folder.Length != 0)
            foreach (var part in folder.Split('/')) LibraryRoot.ValidateName(part);
    }

    private static void EnsureFolders(Sqlite db) => db.Run("""
        CREATE TABLE IF NOT EXISTS ProjectFolders(ProjectId TEXT, Path TEXT, PRIMARY KEY(ProjectId,Path))
        """);

    private static string ProjectId(Sqlite db, string project)
    {
        EnsureFolders(db);
        string key = ProjectKey(project);
        db.Run("INSERT OR IGNORE INTO Projects VALUES(?,?)", Guid.NewGuid().ToString("N"), key);
        return db.Run("SELECT Id FROM Projects WHERE Root=?", key)!;
    }

    private static void Remember(Sqlite db, string projectId, string folder)
    {
        while (folder.Length > 0)
        {
            db.Run("INSERT OR IGNORE INTO ProjectFolders VALUES(?,?)", projectId, folder);
            int end = folder.LastIndexOf('/');
            if (end < 0) break;
            folder = folder[..end];
        }
    }

    private static HashSet<string> VirtualFolders(Sqlite db, string projectId)
    {
        var paths = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        db.Query("""
            SELECT Path FROM ProjectFolders WHERE ProjectId=?
            UNION SELECT Folder FROM ProjectImages WHERE ProjectId=?
            """, col =>
        {
            string path = col(0);
            while (path.Length != 0 && paths.Add(path))
            {
                int end = path.LastIndexOf('/');
                if (end < 0) break;
                path = path[..end];
            }
        }, projectId, projectId);
        return paths;
    }

    internal void EnsurePictureFolder(string path)
    {
        if (!path.StartsWith("images/") || LibraryRoot.Reserved(path)) throw new IOException("图片默认目录无效。");
        if (!File.Exists(_path)) { using var created = Open(); }
        using var db = Open();
        db.Run("CREATE TABLE IF NOT EXISTS KnownFolders(Path TEXT PRIMARY KEY)");
        foreach (string folder in new[] { path, "images/默认资源/文档", "images/默认资源/音乐", "images/默认资源/视频" })
        {
            string key = folder == path ? "initial-pictures" : folder;
            if (db.Run("SELECT 1 FROM KnownFolders WHERE Path=?",key) != null) continue;
            string dir = LibraryRoot.Managed(root,folder);
            if (!File.Exists(dir)) Directory.CreateDirectory(dir);
            db.Run("INSERT OR IGNORE INTO KnownFolders VALUES(?)",key);
        }
    }

    internal string[] Folders(string? project)
    {
        if (project == null)
        {
            string images = LibraryRoot.Managed(root, "images");
            return !Directory.Exists(images) ? [] : Directory.EnumerateDirectories(images, "*", LibraryRoot.Subtree)
                .Select(p => Path.GetRelativePath(root, p).Replace('\\', '/')).Order().ToArray();
        }
        if (!File.Exists(_path)) return [];
        using var db = Open();
        string? id = db.Run("SELECT Id FROM Projects WHERE Root=?", ProjectKey(project));
        if (id == null) return [];
        EnsureFolders(db);
        return VirtualFolders(db, id).Order().ToArray();
    }

    internal void CreateFolder(string? project, string parent, string name)
    {
        LibraryRoot.ValidateName(name);
        CheckFolder(parent);
        string path = Join(parent, name);
        if (project == null)
        {
            if (LibraryRoot.Reserved(path)) throw new IOException("待整理目录仅供系统暂存。");
            var target = LibraryRoot.Managed(root, path);
            if (Directory.Exists(target)) throw new IOException("此目录已存在。");
            Directory.CreateDirectory(target);
            return;
        }
        using var db = Open();
        db.Run("BEGIN IMMEDIATE");
        string id = ProjectId(db, project);
        if (VirtualFolders(db, id).Contains(path)) throw new IOException("此虚拟目录已存在。");
        Remember(db, id, path);
        db.Run("COMMIT");
    }

    internal void RepairPath(ImageResource old, string relative)
    {
        using var db = Open();
        db.Run("UPDATE Resources SET Path=? WHERE Id=? AND Path=?", relative, old.Id.ToString("N"), old.RelativePath);
    }

    // A folder operation preserves its subtree. Project targets never write physical files.
    internal (string Path, ImageResource? Image) Transfer(string? sourceProject, string? targetProject, string source, string destination,
        ImageResource? file, bool copy, string? rename = null, ImageResource? replay = null)
    {
        CheckFolder(source);
        CheckFolder(destination);
        if (!copy && (sourceProject == null) != (targetProject == null))
            throw new IOException("全局库和项目库之间只能复制。");
        if (sourceProject != null && targetProject == null)
            throw new IOException("项目原图副本需通过导入流程检查重复。");
        if (sourceProject != null && targetProject != null && ProjectKey(sourceProject) == ProjectKey(targetProject))
            sourceProject = targetProject;
        if (file == null && (source.Length == 0 || sourceProject == null && source == "images"))
            throw new IOException("不能移动资源库根目录。");
        if (rename != null) LibraryRoot.ValidateName(rename);
        string target = file == null ? Join(destination, rename ?? source.Split('/')[^1]) : destination;
        if (file == null && sourceProject == targetProject && Inside(destination, source))
            throw new IOException("不能将目录放入自身或子目录。");
        if (targetProject == null && LibraryRoot.Reserved(target) ||
            sourceProject == null && file == null && LibraryRoot.Reserved(source))
            throw new IOException("待整理目录仅供系统暂存。");
        if (file == null && copy && sourceProject == targetProject && source.Equals(target, StringComparison.OrdinalIgnoreCase))
        {
            var folders = Folders(sourceProject).ToHashSet(StringComparer.OrdinalIgnoreCase);
            string original = target;
            for (int i = 2; folders.Contains(target); i++) target = $"{original} ({i})";
        }
        if (file == null && sourceProject == targetProject && Inside(target, source))
            throw new IOException("不能将目录放入自身或子目录。");
        using var db = Open();
        db.Run("BEGIN IMMEDIATE");
        var undo = new Stack<Action>();
        try
        {
            if (file != null && sourceProject == null &&
                !string.Equals(Path.GetDirectoryName(file.RelativePath)?.Replace('\\','/'), source, StringComparison.OrdinalIgnoreCase))
                throw new IOException("源目录已改变，请刷新。");
            ImageResource? result = null;
            if (targetProject != null)
                TransferVirtual(db, targetProject, sourceProject, source, target, file, copy, rename);
            else if (file != null)
                result = TransferFile(db, file, target, copy, rename, undo, replay);
            else TransferDirectory(db, source, target, copy, undo);
            if (targetProject == null && !copy) RetireUncheck(db, source, file?.Id);
            db.Run("COMMIT");
            return (target,result);
        }
        catch
        {
            while (undo.TryPop(out var restore)) restore();
            throw;
        }
    }

    private static List<ImageResource> GlobalItems(Sqlite db, string folder)
    {
        var items = new List<ImageResource>();
        db.Query("""
            SELECT r.Id,r.Checksum,r.Path,i.PixelWidth,i.PixelHeight,r.Name FROM Resources r
            JOIN Images i ON r.Id=i.Id WHERE r.Kind='Image'
            """, col =>
        {
            if (Inside(col(2).Replace('\\', '/'), folder)) items.Add(ReadImage(col));
        });
        return items;
    }

    private void TransferVirtual(Sqlite db, string project, string? sourceProject, string source, string target,
        ImageResource? image, bool copy, string? rename)
    {
        string pid = ProjectId(db, project);
        bool local = sourceProject != null;
        string origin = sourceProject == null || sourceProject == project ? pid :
            db.Run("SELECT Id FROM Projects WHERE Root=?", ProjectKey(sourceProject)) ?? throw new IOException("原项目已失效。");
        var paths = VirtualFolders(db, pid);
        if (!local && image == null && !Directory.Exists(LibraryRoot.Managed(root, source)))
            throw new IOException("原文件夹不存在。");
        if (image == null && paths.Contains(target)) throw new IOException("目标已存在同名目录。");
        void Add(string id, string folder, string alias)
        {
            if (db.Run("SELECT Id FROM Images WHERE Id=?", id) == null) throw new IOException("资源已失效。");
            if (db.Run("SELECT 1 FROM ProjectImages WHERE ProjectId=? AND ResourceId=? AND Folder=?", pid, id, folder) != null)
                throw new IOException("目标目录已经引用该图片。");
            db.Run("INSERT INTO ProjectImages VALUES(?,?,?,?)", pid, id, folder, alias);
        }
        if (image != null)
        {
            string id = image.Id.ToString("N");
            string alias = local ? db.Run("SELECT Alias FROM ProjectImages WHERE ProjectId=? AND ResourceId=? AND Folder=?",
                origin, id, source) ?? throw new IOException("原引用已失效。") : "";
            if (local && origin == pid && rename != null && source == target)
            {
                db.Run("UPDATE ProjectImages SET Alias=? WHERE ProjectId=? AND ResourceId=? AND Folder=?", rename, pid, id, source);
                return;
            }
            Add(id, target, alias);
            if (local) TransferNotes(db, origin, pid, source, target, copy, id);
            if (local && !copy) db.Run("DELETE FROM ProjectImages WHERE ProjectId=? AND ResourceId=? AND Folder=?", origin, id, source);
            if (local) Remember(db, origin, source);
        }
        else if (local)
        {
            if (origin != pid) paths = VirtualFolders(db, origin);
            if (!paths.Contains(source)) throw new IOException("原目录已失效。");
            if (!copy) MovePins(db, origin, source, target, pid);
            foreach (string folder in paths.Where(p => Inside(p, source)))
            {
                string next = target + folder[source.Length..];
                Remember(db, pid, next);
                TransferNotes(db, origin, pid, folder, next, copy);
                EnsureDocuments(db);
                db.Run("INSERT INTO DocumentLinks SELECT ?,?,Doc,Alias FROM DocumentLinks WHERE ProjectId=? AND Folder=?",pid,next,origin,folder);
                if (!copy) db.Run("DELETE FROM DocumentLinks WHERE ProjectId=? AND Folder=?",origin,folder);
                db.Run("INSERT INTO ProjectImages SELECT ?,ResourceId,?,Alias FROM ProjectImages WHERE ProjectId=? AND Folder=?",
                    pid, next, origin, folder);
                if (copy) continue;
                db.Run("DELETE FROM ProjectImages WHERE ProjectId=? AND Folder=?", origin, folder);
                db.Run("DELETE FROM ProjectFolders WHERE ProjectId=? AND Path=?", origin, folder);
            }
        }
        else
        {
            foreach (var doc in Documents(db,null).Where(d => Inside(d.Directory,source)))
                db.Run("INSERT INTO DocumentLinks(ProjectId,Folder,Doc) VALUES(?,?,?)",pid,target + doc.Directory[source.Length..],doc.Id);
            foreach (string dir in Folders(null).Where(p => Inside(p, source))) Remember(db, pid, target + dir[source.Length..]);
            foreach (var item in GlobalItems(db, source))
                Add(item.Id.ToString("N"), target + Path.GetDirectoryName(item.RelativePath)!.Replace('\\','/')[source.Length..], "");
        }
        Remember(db, pid, target);
    }

    private static string AvailableName(string caption, HashSet<string> names)
    {
        string name = caption;
        for (int n = 2; names.Contains(name); n++)
            name = $"{Path.GetFileNameWithoutExtension(caption)} ({n}){Path.GetExtension(caption)}";
        return name;
    }

    private static HashSet<string> FolderNames(Sqlite db, string parent, string? except)
    {
        var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        db.Query("SELECT Id,Path,Name FROM Resources WHERE Kind='Image' AND substr(Path,1,length(?))=? COLLATE NOCASE", col =>
        {
            if (string.Equals(Path.GetDirectoryName(col(1)), parent, StringComparison.OrdinalIgnoreCase) && col(0) != except)
                names.Add(col(2).Length == 0 ? Path.GetFileName(col(1)) : col(2));
        }, parent, parent);
        return names;
    }

    private ImageResource TransferFile(Sqlite db, ImageResource item, string folder, bool copy, string? rename, Stack<Action> undo, ImageResource? replay = null)
    {
        string id = item.Id.ToString("N");
        if (db.Run("SELECT Path FROM Resources WHERE Id=?", id) != item.RelativePath)
            throw new IOException("原图位置已变更，请刷新。");
        string old = LibraryRoot.ImageFile(root, item.RelativePath);
        string name = rename ?? item.Caption;
        if (rename != null && !Path.HasExtension(name)) name += item.Extension;
        if (rename != null && !string.Equals(Path.GetExtension(name), Path.GetExtension(item.Caption), StringComparison.OrdinalIgnoreCase)
            && !string.Equals(Path.GetExtension(name), item.Extension, StringComparison.OrdinalIgnoreCase))
            throw new IOException("重命名时请保留图片格式。");
        string dir = LibraryRoot.Managed(root, folder);
        if (!Directory.Exists(dir)) throw new IOException("目标目录不存在。");
        var names = FolderNames(db, Path.GetRelativePath(root, dir), copy ? null : id);
        if (names.Contains(name))
        {
            if (!copy) throw new IOException("目标已有同名图片，请先重命名。");
            name = AvailableName(item.Caption, names);
        }
        string leaf = Path.GetFileName(old);
        if (copy) { id = Guid.NewGuid().ToString("N"); leaf = id + "-" + item.Checksum + item.Extension; }
        else if (rename != null)
            leaf = Path.GetFileNameWithoutExtension(leaf).Split('~')[0] + "~" + Path.GetFileNameWithoutExtension(name) + item.Extension;
        if (replay != null)
        {
            if (copy || replay.Id != item.Id || replay.Checksum != item.Checksum || ActiveImage(db,item.Id) != item)
                throw new IOException("图片内容或名称已变化。");
            leaf = Path.GetFileName(replay.RelativePath);
            name = replay.Name;
        }
        string relative = Path.GetRelativePath(root, Path.Combine(dir, leaf));
        string next = LibraryRoot.ImageFile(root, relative);
        if (copy)
        {
            File.Copy(old, next);
            undo.Push(() => File.Delete(next));
            using var input = File.OpenRead(next);
            if (Convert.ToHexString(SHA256.HashData(input)) != item.Checksum) throw new IOException("原图校验失败。");
            db.Run("INSERT INTO Resources VALUES(?,'Image',?,?,?)", id, relative, item.Checksum, name);
            db.Run("INSERT INTO Images VALUES(?,?,?)", id, item.Width.ToString(), item.Height.ToString());
            EnsureCatalog(db);
            db.Run("INSERT INTO Annotations SELECT Scope,Folder,?,Tags,Note FROM Annotations WHERE Scope='' AND Id=?",
                id, item.Id.ToString("N"));
        }
        else
        {
            if (old != next)
            {
                File.Move(old, next);
                undo.Push(() => File.Move(next, old));
            }
            db.Run("UPDATE Resources SET Path=?,Name=? WHERE Id=?", relative, name, id);
        }
        return item with { Id = Guid.Parse(id), RelativePath = relative, Name = name };
    }

    private void TransferDirectory(Sqlite db, string source, string target, bool copy, Stack<Action> undo)
    {
        string old = LibraryRoot.Managed(root, source), next = LibraryRoot.Managed(root, target);
        if (Directory.Exists(next) || File.Exists(next)) throw new IOException("目标已有同名项目。");
        var items = GlobalItems(db, source);
        var texts = Documents(db,null).Where(d => Inside(d.Directory,source)).ToList();
        if (!Directory.Exists(old)) throw new IOException("源文件夹不存在。");
        if (copy)
        {
            var dirs = Folders(null).Where(p => Inside(p, source)).OrderBy(p => p.Length).ToArray();
            if (dirs.Length == 0) throw new IOException("源文件夹不存在。");
            foreach (var dir in dirs)
            {
                string path = LibraryRoot.Managed(root, target + dir[source.Length..]);
                Directory.CreateDirectory(path);
                undo.Push(() => Directory.Delete(path));
            }
            foreach (var doc in texts)
            {
                string relative = target + doc.Relative[source.Length..];
                string dest = DocumentPath(root,relative);
                File.Copy(DocumentPath(root,doc.Relative),dest);
                undo.Push(() => File.Delete(dest));
                db.Run("INSERT INTO Documents(Id,Path) VALUES(?,?)",Guid.NewGuid().ToString("N"),relative);
            }
            foreach (var file in items)
                TransferFile(db, file, target + Path.GetDirectoryName(file.RelativePath)!.Replace('\\','/')[source.Length..], true, null, undo);
            return;
        }
        var indexed = items.Select(i => LibraryRoot.ImageFile(root, i.RelativePath)).ToHashSet(StringComparer.OrdinalIgnoreCase);
        foreach (var doc in texts) indexed.Add(DocumentPath(root,doc.Relative));
        var pending = new Stack<string>();
        pending.Push(old);
        while (pending.TryPop(out var current))
        {
            foreach (string path in Directory.EnumerateFileSystemEntries(current))
            {
                if (File.GetAttributes(path).HasFlag(FileAttributes.ReparsePoint))
                    throw new IOException("目录含有链接，无法整体移动。");
                if (Directory.Exists(path)) pending.Push(path);
                else if (!indexed.Contains(path)) throw new IOException("目录含有未登记文件，无法整体移动。");
            }
        }
        if (indexed.Any(p => !File.Exists(p))) throw new IOException("目录中的原图缺失。");
        MovePins(db, "", source, target);
        Directory.Move(old, next);
        undo.Push(() => Directory.Move(next, old));
        foreach (var doc in texts)
            db.Run("UPDATE Documents SET Path=? WHERE Id=?",target + doc.Relative[source.Length..],doc.Id);
        foreach (var file in items)
            db.Run("UPDATE Resources SET Path=? WHERE Id=?", Path.GetRelativePath(root,
                Path.Combine(next, Path.GetRelativePath(old, Path.Combine(root, file.RelativePath)))), file.Id.ToString("N"));
    }
}
