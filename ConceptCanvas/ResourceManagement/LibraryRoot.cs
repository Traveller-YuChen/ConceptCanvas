using System.IO;

namespace ConceptCanvas.ResourceManagement;

internal static class LibraryRoot
{
    private static readonly string Data = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "ConceptCanvas");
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
        return Choose(Path.Combine(Data, "Resources"), AppContext.BaseDirectory);
    }

    internal static string Choose(string legacy, string application) =>
        File.Exists(Path.Combine(legacy, "resources.db")) || Directory.Exists(Path.Combine(legacy, "images"))
            ? legacy : Path.Combine(application, "Resource");

    internal static void Check(string root)
    {
        // Do not follow junctions or symbolic links in managed paths, including SQLite side files.
        for (var dir = new DirectoryInfo(root); dir != null; dir = dir.Parent) RejectLink(dir.FullName);
        foreach (var name in new[] { "images", "RecycleBin", "resources.db", "resources.db-journal", "resources.db-wal", "resources.db-shm" })
            RejectLink(Path.Combine(root, name));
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
        string path = root;
        foreach (string part in parts)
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
        string path = Path.Combine(root, "RecycleBin", leaf);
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
            var index = Path.Combine(path, "resources.db");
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
        try { File.WriteAllText(temp, path); File.Move(temp, Setting, true); }
        finally { if (File.Exists(temp)) File.Delete(temp); }
    }
}
