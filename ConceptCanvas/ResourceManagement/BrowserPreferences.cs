using System.IO;
using System.Text.Json;

namespace ConceptCanvas.ResourceManagement;

internal sealed record BrowserPreferences(string Location = "主页", string? Project = null,
    bool GlobalContent = false, bool GlobalDeep = false, bool ProjectContent = false, bool ProjectDeep = false,
    int DuplicateMode = 0, bool WarnCrossLibraryCut = true,
    int RecentLimit = 6, string[]? RecentPaths = null, string[]? HiddenDefaults = null,
    string Types = "图片=png,jpg,jpeg,bmp,gif,webp,svg,tif,tiff,ico\n文档=pdf,doc,docx,xls,xlsx,ppt,pptx\n纯文本=txt,log\nMarkdown=md,markdown\n音频=mp3,wav,flac,ogg,m4a\n视频=mp4,mkv,avi,mov,webm\n压缩文件=zip,rar,7z,tar,gz", bool FlatPaths = false, string PictureFolder = "images/默认资源/图片", string[]? PinOrder = null,
    bool PromptFolderConflict = false, FolderChoice SilentFolderChoice = FolderChoice.Merge,
    bool RouteProjectPictures = false, string Routes = "")
{
    internal static Dictionary<string,string[]> Groups(string? text = null)
    {
        var result = new Dictionary<string,string[]>(StringComparer.OrdinalIgnoreCase);
        var used = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var line in (text ?? Current.Types ?? "").Split('\n',StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries))
        {
            var pair = line.Split('=',2,StringSplitOptions.TrimEntries);
            if (pair.Length != 2 || pair[0] is "" or "全部类型" or "其他") throw new IOException("请按 图片=png,jpg 的格式填写，每行一类。");
            var list = pair[1].Split([',','，'],StringSplitOptions.TrimEntries).Select(p => p.TrimStart('.')).ToArray();
            if (list.Any(p => p.Length == 0 || !p.All(char.IsLetterOrDigit) || !used.Add(p)) || !result.TryAdd(pair[0],list))
                throw new IOException("请检查空项、重复类型或重复后缀。");
        }
        return result;
    }

    internal static string TypeOf(string extension)
    {
        foreach (var (name,suffixes) in Groups())
            if (suffixes.Contains(extension.TrimStart('.'),StringComparer.OrdinalIgnoreCase)) return name;
        return "其他";
    }

    internal Dictionary<string,string> Destinations()
    {
        var result = new Dictionary<string,string>(StringComparer.OrdinalIgnoreCase);
        if (RouteProjectPictures) result["图片"] = PictureFolder;
        foreach (var line in (Routes ?? "").Split('\n',StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries))
        {
            var pair = line.Split('=',2,StringSplitOptions.TrimEntries);
            if (pair.Length != 2 || pair[0].Length == 0) throw new IOException("定向目录格式应为 类型=目录。");
            string folder = pair[1].Replace('\\','/');
            foreach (string part in folder.Split('/')) LibraryRoot.ValidateName(part);
            if (LibraryRoot.Reserved("images/" + folder) || !result.TryAdd(pair[0],"images/" + folder))
                throw new IOException("不能指定待整理或重复指定同一类型。");
        }
        return result;
    }

    internal static event Action? Changed;
    private static readonly string FileName = LibraryRoot.Overridden
        ? Path.Combine(AppContext.BaseDirectory, ".runtime-data", "browser.json")
        : Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "ConceptCanvas", "browser.json");
    internal static BrowserPreferences Current { get; private set; } = Load();

    private static BrowserPreferences Load()
    {
        try
        {
            var json = File.ReadAllText(FileName);
            var prefs = JsonSerializer.Deserialize<BrowserPreferences>(json) ?? new();
            if (prefs.Types == "图片=png,jpg,jpeg,bmp\nMarkdown=md\n纯文本=txt")
                prefs = prefs with { Types = new BrowserPreferences().Types };
            // Only upgrade the previous factory path. Leave user directories on disk.
            return prefs.PictureFolder == "images/图片" && !json.Contains("\"SilentFolderChoice\"")
                ? prefs with { PictureFolder = new BrowserPreferences().PictureFolder } : prefs;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException) { return new(); }
    }

    internal static void Save(BrowserPreferences value)
    {
        if (Current == value) return;
        Directory.CreateDirectory(Path.GetDirectoryName(FileName)!);
        var temp = FileName + "." + Guid.NewGuid().ToString("N");
        try { File.WriteAllText(temp, JsonSerializer.Serialize(value)); File.Move(temp, FileName, true); }
        finally { if (File.Exists(temp)) File.Delete(temp); }
        bool notify = Current.Types != value.Types || Current.RecentLimit != value.RecentLimit ||
            Current.PictureFolder != value.PictureFolder;
        Current = value;
        if (notify) Changed?.Invoke();
    }
}
