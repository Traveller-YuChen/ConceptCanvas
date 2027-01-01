using System.IO;

namespace ConceptCanvas.ResourceManagement;

internal static class LibraryRoot
{
    private static readonly bool Portable = AppContext.TryGetSwitch("ConceptCanvas.Portable", out bool flag) && flag;
    internal static readonly string LegacyData = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "ConceptCanvas");
    internal static readonly string Data = Portable ? Path.Combine(AppContext.BaseDirectory, "Data") : LegacyData;
    internal static string DefaultLibrary => Path.Combine(Data, "Resources");
    private static readonly string Setting = Path.Combine(Data, "library-root.txt");
    internal static bool Overridden => Path.IsPathFullyQualified(
        Environment.GetEnvironmentVariable("CONCEPTCANVAS_RESOURCES") ?? "");

    internal static string Resolve()
    {
        if (Overridden) return Environment.GetEnvironmentVariable("CONCEPTCANVAS_RESOURCES")!;
        if (File.Exists(Setting))
        {
            string path;
            try { path = File.ReadAllText(Setting).Trim(); }
            catch (IOException) { path = ""; }
            catch (UnauthorizedAccessException) { path = ""; }
            if (Path.IsPathFullyQualified(path)) return path;
        }
        if (Portable) return DefaultLibrary;
        return Choose(Path.Combine(Data, "Resources"), AppContext.BaseDirectory);
    }

    internal static string Choose(string legacy, string application) =>
        File.Exists(Index(legacy)) || Directory.Exists(Path.Combine(legacy, "images"))
            ? legacy : Path.Combine(application, "Resource");

    // Existing libraries keep their disk layout. Indexed paths stay stable across both layouts.
    internal static string Metadata(string root)
    {
        string folder = Path.Combine(root,".conceptcanvas");
        if (!File.Exists(Path.Combine(root,"resources.db"))) return folder;
        if (File.Exists(Path.Combine(folder,"resources.db"))) throw new IOException("检测到两个资源索引，请检查资源库位置。");
        return root;
    }

    internal static string Index(string root) => Path.Combine(Metadata(root),"resources.db");
    internal static string Bin(string root) => Path.Combine(Metadata(root),"RecycleBin");
    internal static string Staging(string root) => Metadata(root) == root
        ? Path.Combine(root,"images","Uncheck") : Path.Combine(Metadata(root),"Uncheck");
    internal static bool Reserved(string path) =>
        path.Replace('\\','/').Equals("images/Uncheck",StringComparison.OrdinalIgnoreCase) ||
        path.Replace('\\','/').StartsWith("images/Uncheck/",StringComparison.OrdinalIgnoreCase);

    internal static string RelativeFile(string root,string full)
    {
        string relative = Path.GetRelativePath(Staging(root),full);
        return relative.StartsWith(".." + Path.DirectorySeparatorChar) || Path.IsPathRooted(relative) || relative == ".."
            ? Path.GetRelativePath(root,full) : Path.Combine("images","Uncheck",relative);
    }

    internal static IEnumerable<string> ImageFiles(string root,string pattern)
    {
        Check(root);
        string images = Path.Combine(root,"images");
        if (Directory.Exists(images))
            foreach (string path in Directory.EnumerateFiles(images,pattern,Subtree)) yield return path;
        if (Metadata(root) != root && Directory.Exists(Staging(root)))
            foreach (string path in Directory.EnumerateFiles(Staging(root),pattern,Subtree)) yield return path;
    }

    internal static void Check(string root)
    {
        // Do not follow junctions or symbolic links in managed paths, including SQLite side files.
        for (var dir = new DirectoryInfo(root); dir != null; dir = dir.Parent) RejectLink(dir.FullName);
        RejectLink(Path.Combine(root,".conceptcanvas"));
        RejectLink(Path.Combine(root,"images"));
        RejectLink(Staging(root));
        foreach (var name in new[] { "RecycleBin", "resources.db", "resources.db-journal", "resources.db-wal", "resources.db-shm" })
            RejectLink(Path.Combine(Metadata(root), name));
    }

    internal static void RejectLink(string path)
    {
        try
        {
            if (File.GetAttributes(path).HasFlag(FileAttributes.ReparsePoint))
                throw new IOException("资源库路径包含链接或联接点：" + path);
        }
        catch (FileNotFoundException) { }
        catch (DirectoryNotFoundException) { }
    }

    internal static void ValidateName(string name)
    {
        var device = name.Split('.')[0].TrimEnd().ToUpperInvariant();
        if (string.IsNullOrWhiteSpace(name) || name != name.Trim() || name.EndsWith('.') ||
            name.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0 ||
            device is "CON" or "PRN" or "AUX" or "NUL" or "CONIN$" or "CONOUT$" ||
            device.Length == 4 && (device.StartsWith("COM") || device.StartsWith("LPT")) &&
                "0123456789¹²³".Contains(device[3]))
            throw new IOException("名称无效：" + name);
    }

    internal static string Managed(string root, string relative)
    {
        Check(root);
        string[] parts = relative.Split('/', '\\');
        if (parts[0] != "images") throw new IOException("路径超出图片库。");
        bool staging = Reserved(relative);
        string path = staging ? Staging(root) : root;
        foreach (string part in parts.Skip(staging ? 2 : 0))
        {
            ValidateName(part);
            path = Path.Combine(path, part);
            RejectLink(path);
        }
        return path;
    }

    internal static string BackupFile(string root, string leaf)
    {
        Check(root);
        ValidateName(leaf);
        if (!ResourceManager.Supports(leaf) || !Guid.TryParseExact(Path.GetFileNameWithoutExtension(leaf), "N", out _))
            throw new IOException("回收站文件名无效。");
        string path = Path.Combine(Bin(root), leaf);
        RejectLink(path);
        return path;
    }

    internal static string ImageFile(string root, string relative)
    {
        if (!ResourceManager.Supports(relative)) throw new IOException("图片路径无效。");
        return Managed(root, relative);
    }

    internal static readonly EnumerationOptions Subtree = new()
    {
        RecurseSubdirectories = true, AttributesToSkip = FileAttributes.ReparsePoint, IgnoreInaccessible = false
    };

    internal static void ValidateSelection(string path)
    {
        Check(path);
        if (Directory.EnumerateFileSystemEntries(path).Any())
        {
            var index = Index(path);
            if (!File.Exists(index)) throw new IOException("请选择空目录或已有的资源库。");
            using var db = new Sqlite(index);
            db.Run("SELECT Id, Kind, Path, Checksum FROM Resources LIMIT 1");
            db.Run("SELECT Id, PixelWidth, PixelHeight FROM Images LIMIT 1");
            if (db.Run("PRAGMA user_version") is not ("0" or "1")) throw new IOException("资源库版本不兼容。");
        }
        using (new FileStream(Path.Combine(path, Path.GetRandomFileName()), FileMode.CreateNew, FileAccess.Write, FileShare.None, 4096, FileOptions.DeleteOnClose)) { }
    }

    internal static void Select(string path)
    {
        ValidateSelection(path);
        Directory.CreateDirectory(Data);
        var temp = Setting + "." + Guid.NewGuid().ToString("N");
        try { File.WriteAllText(temp, Portable && string.Equals(path, DefaultLibrary, StringComparison.OrdinalIgnoreCase) ? "" : path); File.Move(temp, Setting, true); }
        finally { if (File.Exists(temp)) File.Delete(temp); }
    }
}
