using System.IO;

namespace ConceptCanvas.Application.Navigation.Pages.DataSources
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

        public Task SaveTextAsync(string path, string content)
        {
            var dir = Path.GetDirectoryName(path);
            if (!string.IsNullOrWhiteSpace(dir))
            {
                Directory.CreateDirectory(dir);
            }

            EnsureWritableFile(path);
            File.WriteAllText(path, content ?? string.Empty);
            _cachedPath = path;
            _cachedText = content ?? string.Empty;
            return Task.CompletedTask;
        }

        public void Unload()
        {
            _cachedText = null;
            _cachedPath = null;
        }

        private static void EnsureWritableFile(string path)
        {
            if (!File.Exists(path))
            {
                return;
            }

            var attrs = File.GetAttributes(path);
            var normalized = attrs & ~FileAttributes.ReadOnly & ~FileAttributes.Hidden;
            if (normalized != attrs)
            {
                File.SetAttributes(path, normalized);
            }
        }
    }
}
