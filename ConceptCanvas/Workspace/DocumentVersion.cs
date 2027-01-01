using System.IO;
using System.Security.Cryptography;

namespace ConceptCanvas.Workspace;

// 以实际读写的字节为准，保留编码、BOM 和换行差异。
internal sealed record DocumentVersion(string? Digest)
{
    internal bool Missing => Digest == null;

    internal static DocumentVersion Read(Stream input) =>
        new(Convert.ToHexString(SHA256.HashData(input)));

    internal static DocumentVersion ReadTarget(string path)
    {
        try
        {
            using var input = File.Open(path, FileMode.Open, FileAccess.Read, FileShare.Read);
            return Read(input);
        }
        catch (FileNotFoundException) { return new(Digest: null); }
        catch (DirectoryNotFoundException) { return new(Digest: null); }
    }

    internal void Verify(string path)
    {
        var current = ReadTarget(path);
        if (current != this) throw new DocumentConflictException(path, current, Missing);
    }
}

internal sealed class DocumentConflictException(string path, DocumentVersion current, bool expectedMissing)
    : IOException(current.Missing ? "原文件已被移动或删除。"
        : expectedMissing ? "目标文件已存在。" : "磁盘文件已在外部更改。")
{
    internal string Target { get; } = path;
    internal DocumentVersion Current { get; } = current;
}
