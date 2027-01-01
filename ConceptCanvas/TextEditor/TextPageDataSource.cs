using System.IO;
using ConceptCanvas.Workspace;
using CommitMode = ConceptCanvas.Workspace.DocumentFileWriter.CommitMode;

namespace ConceptCanvas.TextEditor
{
    public sealed class TextPageDataSource
    {
        private string? _cachedText;
        private string? _cachedPath;

        public Task<string> LoadTextAsync(string path)
        {
            if (_cachedText != null && string.Equals(_cachedPath, path, StringComparison.OrdinalIgnoreCase))
            {
                return Task.FromResult(_cachedText);
            }

            var content = File.Exists(path)
                ? File.ReadAllText(path)
                : string.Empty;

            _cachedPath = path;
            _cachedText = content;
            return Task.FromResult(content);
        }

        internal (string Content, DocumentVersion Version) ReadWorkingCopy(string path)
        {
            using var input = File.OpenRead(path);
            var version = DocumentVersion.Read(input);
            input.Position = 0;
            using var reader = new StreamReader(input);
            return (reader.ReadToEnd(), version);
        }

        internal DocumentVersion SaveDocument(string path, string content, DocumentVersion? expected)
        {
            // 先生成将提交的字节，成功后直接使用其摘要，不重新读取可能已变化的目标。
            byte[] bytes = new System.Text.UTF8Encoding(false, true).GetBytes(content);
            using var input = new MemoryStream(bytes, writable: false);
            var next = DocumentVersion.Read(input);
            bool create = expected == null || expected.Missing;
            DocumentFileWriter.Write(path, create ? CommitMode.CreateNew : CommitMode.ReplaceExisting,
                output => output.Write(bytes), expected);
            return next;
        }

        internal void SaveText(string path, string content, bool overwrite = true)
        {
            string directory = Path.GetDirectoryName(Path.GetFullPath(path))!;
            Directory.CreateDirectory(directory);
            DocumentFileWriter.Write(path, overwrite ? CommitMode.ReplaceExisting : CommitMode.CreateNew, output =>
            {
                using var writer = new StreamWriter(output, leaveOpen: true);
                writer.Write(content);
            });
            _cachedPath = path;
            _cachedText = content;
        }

        public void Unload()
        {
            _cachedText = null;
            _cachedPath = null;
        }
    }
}
