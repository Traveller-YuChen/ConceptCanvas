using System.IO;
using System.Linq;

namespace ConceptCanvas.Workspace
{
    public static class WorkplaceLayout
    {
        public static readonly bool Installed = AppContext.TryGetSwitch("ConceptCanvas.Installed", out bool enabled) && enabled;
        public static readonly string ProjectRoot = Installed
            ? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "ConceptCanvas")
            : ResolveProjectRoot();
        public static readonly string RuntimeRoot = Path.Combine(ProjectRoot, ".runtime-data");
        public static readonly string ProcessWorkspaceRoot = Path.Combine(RuntimeRoot, "process-workspace");
        public static readonly string DefaultStorageRoot = Path.Combine(RuntimeRoot, "default-storage");

        public static string Temp => Path.Combine(ProcessWorkspaceRoot, "temp");
        public static string TextProcess => Path.Combine(ProcessWorkspaceRoot, "text");
        public static string CanvasProcess => Path.Combine(ProcessWorkspaceRoot, "canvas");

        static WorkplaceLayout()
        {
            EnsureCreated();
        }

        public static void EnsureCreated()
        {
            Directory.CreateDirectory(RuntimeRoot);
            Directory.CreateDirectory(ProcessWorkspaceRoot);
            Directory.CreateDirectory(Temp);
            Directory.CreateDirectory(TextProcess);
            Directory.CreateDirectory(CanvasProcess);
            Directory.CreateDirectory(DefaultStorageRoot);
        }

        public static string BuildCanvasProcessDirectory(string canvasName)
        {
            var safeName = string.IsNullOrWhiteSpace(canvasName) ? "untitled-canvas" : SanitizeFileName(canvasName.Trim());
            var dir = Path.Combine(CanvasProcess, safeName);
            Directory.CreateDirectory(dir);
            return dir;
        }

        public static string BuildDefaultStorageFilePath(string fileName, HashSet<string>? reserved = null)
        {
            var safe = SanitizeFileName(fileName);
            return MakeUniquePath(Path.Combine(DefaultStorageRoot, safe), reserved);
        }

        public static string BuildProcessTextHiddenPath(string fileName)
        {
            var safe = SanitizeFileName(fileName);
            var hiddenName = safe.StartsWith('.') ? safe : "." + safe;
            return MakeUniquePath(Path.Combine(TextProcess, hiddenName));
        }

        public static string SanitizeFileName(string name)
        {
            var invalidChars = Path.GetInvalidFileNameChars();
            var cleaned = new string(name.Select(ch => invalidChars.Contains(ch) ? '_' : ch).ToArray());
            return string.IsNullOrWhiteSpace(cleaned) ? "untitled" : cleaned;
        }

        public static string MakeUniquePath(string fullPath, HashSet<string>? reserved = null)
        {
            if (!File.Exists(fullPath) && !Directory.Exists(fullPath) && reserved?.Contains(fullPath) != true)
            {
                return fullPath;
            }

            var directory = Path.GetDirectoryName(fullPath) ?? ProcessWorkspaceRoot;
            var nameWithoutExt = Path.GetFileNameWithoutExtension(fullPath);
            var ext = Path.GetExtension(fullPath);

            for (var i = 1; i < 10000; i++)
            {
                var candidate = Path.Combine(directory, $"{nameWithoutExt}-{i}{ext}");
                if (!File.Exists(candidate) && !Directory.Exists(candidate) && reserved?.Contains(candidate) != true)
                {
                    return candidate;
                }
            }

            return Path.Combine(directory, $"{nameWithoutExt}-{Guid.NewGuid():N}{ext}");
        }

        private static string ResolveProjectRoot()
        {
            var probes = new[]
            {
                AppContext.BaseDirectory,
                Environment.CurrentDirectory
            };

            foreach (var probe in probes)
            {
                var dir = new DirectoryInfo(probe);
                while (dir != null)
                {
                    var csproj = Path.Combine(dir.FullName, "ConceptCanvas.csproj");
                    if (File.Exists(csproj))
                    {
                        return dir.FullName;
                    }

                    dir = dir.Parent;
                }
            }

            return Environment.CurrentDirectory;
        }
    }
}


