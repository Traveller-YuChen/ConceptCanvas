using System.IO;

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

        internal void SaveText(string path, string content, bool overwrite = true)
        {
            string directory = Path.GetDirectoryName(Path.GetFullPath(path))!;
            Directory.CreateDirectory(directory);
            string temporary = Path.Combine(directory, Path.GetRandomFileName());
            var output = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None);
            try
            {
                using (output)
                {
                    using var writer = new StreamWriter(output, leaveOpen: true);
                    writer.Write(content);
                    writer.Flush();
                    output.Flush(true);
                }
                // 不移除用户设置的只读属性，也不让新草稿覆盖同名文件。
                if (overwrite && File.Exists(path))
                {
                    if ((File.GetAttributes(path) & FileAttributes.ReadOnly) != 0)
                        throw new UnauthorizedAccessException("文件为只读，请解除只读后重试。");
                    File.Replace(temporary, path, null);
                }
                else File.Move(temporary, path);
            }
            finally
            {
                if (File.Exists(temporary)) File.Delete(temporary);
            }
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
