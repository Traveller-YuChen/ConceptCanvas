using ConceptCanvas.CanvasEditor;
using System.IO;

namespace ConceptCanvas.Workspace;

internal enum EntryKind { Folder, Canvas, Text }

// 仅用于本地项目目录。直接打开文件、资源导入各有自己的格式范围。
internal static class WorkspaceNames
{
    internal static EntryKind? FileKind(string extension) => extension.ToLowerInvariant() switch
    {
        CanvasFile.Extension => EntryKind.Canvas,
        ".md" or ".txt" or ".log" => EntryKind.Text,
        _ => null
    };

    internal static string DefaultExtension(EntryKind kind) => kind switch
    {
        EntryKind.Folder => "",
        EntryKind.Canvas => CanvasFile.Extension,
        EntryKind.Text => ".md",
        _ => throw new ArgumentOutOfRangeException(nameof(kind))
    };

    internal static string CompleteName(string name, EntryKind kind)
    {
        if (string.IsNullOrWhiteSpace(name) || name != name.Trim() || name.EndsWith('.') ||
            name.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0)
            throw new ArgumentException("请输入单个名称，首尾不能有空格，末尾不能有点。");
        string stem = name.Split('.')[0].TrimEnd().ToUpperInvariant();
        if (stem is "CON" or "NUL" or "PRN" or "AUX" or "CONIN$" or "CONOUT$" ||
            (stem.Length == 4 && stem[..3] is "COM" or "LPT" && "123456789¹²³".Contains(stem[3])))
            throw new ArgumentException("请避开系统保留名。");
        if (kind == EntryKind.Folder) return name;

        string extension = Path.GetExtension(name);
        if (extension.Length == 0) name += DefaultExtension(kind);
        else if (FileKind(extension) != kind)
            throw new ArgumentException(kind == EntryKind.Canvas ? "请使用 .ccanvas" : "请使用 .md、.txt 或 .log");
        if (string.IsNullOrWhiteSpace(Path.GetFileNameWithoutExtension(name)))
            throw new ArgumentException("请填写文件名。");
        return name;
    }
}
