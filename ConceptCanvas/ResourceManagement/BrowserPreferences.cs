using System.IO;
using System.Text.Json;

namespace ConceptCanvas.ResourceManagement;

internal sealed record BrowserPreferences(string Location = "主页", string? Project = null,
    bool GlobalContent = false, bool GlobalDeep = false, bool ProjectContent = false, bool ProjectDeep = false,
    int DuplicateMode = 0, bool WarnCrossLibraryCut = true)
{
    private static readonly string FileName = LibraryRoot.Overridden
        ? Path.Combine(AppContext.BaseDirectory, ".runtime-data", "browser.json")
        : Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "ConceptCanvas", "browser.json");
    internal static BrowserPreferences Current { get; private set; } = Load();

    private static BrowserPreferences Load()
    {
        try { return JsonSerializer.Deserialize<BrowserPreferences>(File.ReadAllText(FileName)) ?? new(); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException) { return new(); }
    }

    internal static void Save(BrowserPreferences value)
    {
        if (Current == value) return;
        Directory.CreateDirectory(Path.GetDirectoryName(FileName)!);
        var temp = FileName + "." + Guid.NewGuid().ToString("N");
        try { File.WriteAllText(temp, JsonSerializer.Serialize(value)); File.Move(temp, FileName, true); }
        finally { if (File.Exists(temp)) File.Delete(temp); }
        Current = value;
    }
}
