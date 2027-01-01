using System.IO;

namespace ConceptCanvas.Workspace;

internal static class DocumentFileWriter
{
    internal enum CommitMode { CreateNew, MoveOverwrite, ReplaceExisting }

    // 调用方负责内容和目录策略。仅在写入、刷盘和关闭全部成功后提交。
    internal static void Write(string path, CommitMode mode, Action<Stream> writeContent,
        DocumentVersion? expected = null)
    {
        string target = Path.GetFullPath(path);
        string directory = Path.GetDirectoryName(target)!;
        if (expected != null && !Directory.Exists(directory))
        {
            expected.Verify(target);
            throw new DirectoryNotFoundException("原目录不可用，请先恢复目录或另存副本。");
        }
        string temporary = Path.Combine(directory, Path.GetRandomFileName());
        var output = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None);
        try
        {
            using (output)
            {
                writeContent(output);
                output.Flush(flushToDisk: true);
            }

            // 只授权本次核对过的版本。已存在的目标消失时不能退回新建。
            expected?.Verify(target);
            if (mode == CommitMode.ReplaceExisting && (expected != null || File.Exists(target)))
            {
                if ((File.GetAttributes(target) & FileAttributes.ReadOnly) != 0)
                    throw new UnauthorizedAccessException("文件为只读，请解除只读后重试。");
                File.Replace(temporary, target, null);
            }
            else
            {
                File.Move(temporary, target, overwrite: mode == CommitMode.MoveOverwrite);
            }
        }
        catch
        {
            // 清理失败时保留最初的保存错误。成功提交后不再触碰临时路径。
            try { File.Delete(temporary); }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
            throw;
        }
    }
}
