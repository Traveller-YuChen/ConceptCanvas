using ConceptCanvas.Workspace;
using System.IO;

namespace ConceptCanvas.TextEditor
{
    public sealed class TextPageController : PageControllerBase, IPageSaveSupport, ITextPageContent
    {
        private readonly TextPageDataSource _dataSource;
        private readonly PageOpenOptions? _options;
        private PieceTableDocument _text = new(string.Empty);

        private string _title = "Text Page";
        private string _filePath = string.Empty;
        private string _status = "Created";

        private string _hiddenWorkPath = string.Empty;
        private string _targetPath = string.Empty;
        private bool _isOpenedFromExisting;
        internal bool HasBackingFile => _isOpenedFromExisting;

        public TextPageController(Guid pageId, PageState state, object view, TextPageDataSource dataSource, PageOpenOptions? options)
            : base(pageId, state, view, "TextPage")
        {
            _dataSource = dataSource;
            _options = options;
        }

        public string Title
        {
            get => _title;
            private set { _title = value; NotifyPropertyChanged(nameof(Title)); }
        }

        public string FilePath
        {
            get => _filePath;
            private set { _filePath = value; NotifyPropertyChanged(nameof(FilePath)); }
        }

        public string Content => _text.GetText();
        public TextLineBuffer Lines { get; private set; } = new(string.Empty);

        public void ReplaceText(int start, int removed, string current, int added)
        {
            // The native editor owns undo. Its undo/redo events follow the same edit path.
            var insertion = current.Substring(start, added);
            if (!_text.Replace(start, removed, insertion).HasChanges) return;
            Lines.Replace(start, removed, current, added);
            State.IsSaved = false;
            State.LastModifiedTime = DateTime.Now;
            Status = "未保存";
        }

        public string Status
        {
            get => _status;
            private set { _status = value; NotifyPropertyChanged(nameof(Status)); }
        }

        protected override async Task OnInitializeAsync()
        {
            WorkplaceLayout.EnsureCreated();

            if (!string.IsNullOrWhiteSpace(_options?.SourceFilePath))
            {
                InitializeFromExistingFile(_options.SourceFilePath!);
            }
            else
            {
                InitializeAsNewDraft();
            }

            var loaded = await _dataSource.LoadTextAsync(_hiddenWorkPath);
            // Keep editor and storage offsets identical. Convert to LF only on disk.
            var initial = TextNormalization.NormalizeLineEndings(loaded).Replace("\n", "\r\n");
            _text = new PieceTableDocument(initial);
            Lines = new TextLineBuffer(initial);
            NotifyPropertyChanged(nameof(Content));

            Status = _isOpenedFromExisting
                ? "已打开"
                : "新建草稿";

            State.IsSaved = _isOpenedFromExisting;
            State.Path = _targetPath;
            State.LastModifiedTime = null;
        }

        public Task SaveAsync()
        {
            Save();
            return Task.CompletedTask;
        }

        internal void Relocate(string path)
        {
            State.Path = _targetPath = path;
            FilePath = path;
            Title = Path.GetFileName(path);
        }

        internal void Save()
        {
            if (string.IsNullOrWhiteSpace(_hiddenWorkPath) || string.IsNullOrWhiteSpace(_targetPath))
            {
                throw new IOException("未找到文本保存路径。");
            }

            var version = _text.Version;
            var snapshot = TextNormalization.NormalizeLineEndings(Content);
            var draftRelocated = false;
            try
            {
                _dataSource.SaveText(_hiddenWorkPath, snapshot);
            }
            catch (UnauthorizedAccessException)
            {
                var fallbackDraftPath = BuildFallbackDraftPath();
                _dataSource.SaveText(fallbackDraftPath, snapshot);
                _hiddenWorkPath = fallbackDraftPath;
                draftRelocated = true;
            }

            _dataSource.SaveText(_targetPath, snapshot, overwrite: _isOpenedFromExisting);
            _isOpenedFromExisting = true;

            Title = Path.GetFileName(_targetPath);
            Status = draftRelocated
                ? "已保存 · 草稿已转移"
                : "已保存";

            State.IsSaved = version == _text.Version;
            if (!State.IsSaved) Status = "未保存";
            State.LastModifiedTime = DateTime.Now;
            State.Path = _targetPath;
            FilePath = _targetPath;
        }

        protected override Task OnActivateAsync()
        {
            if (!State.IsSaved)
            {
                Status = "未保存";
            }
            return Task.CompletedTask;
        }

        protected override Task OnDeactivateAsync()
        {
            if (!State.IsSaved)
            {
                Status = "未保存";
            }
            return Task.CompletedTask;
        }

        protected override Task OnDisposeAsync()
        {
            // Keep draft for recovery on close/dispose.
            _dataSource.Unload();
            return Task.CompletedTask;
        }

        private void InitializeAsNewDraft()
        {
            var extension = NormalizeExtension(_options?.TextExtension);
            var prefix = string.IsNullOrWhiteSpace(_options?.TextPrefix)
                ? "new-text"
                : WorkplaceLayout.SanitizeFileName(_options!.TextPrefix!);

            var displayFileName = $"{prefix}{extension}";
            var finalPath = WorkplaceLayout.BuildDefaultStorageFilePath(displayFileName, _options?.ReservedTextPaths);
            var draftPath = WorkplaceLayout.BuildProcessTextHiddenPath(displayFileName + ".draft");

            File.WriteAllText(draftPath, string.Empty);
            NormalizeDraftFileAttributes(draftPath);

            _targetPath = finalPath;
            _hiddenWorkPath = draftPath;
            _isOpenedFromExisting = false;
            Title = Path.GetFileName(finalPath);
            FilePath = finalPath;
        }

        private void InitializeFromExistingFile(string sourcePath)
        {
            var fullSource = Path.GetFullPath(sourcePath);
            var sourceName = Path.GetFileName(fullSource);
            var draftName = $".{sourceName}.{Guid.NewGuid():N}.tmp";
            var draftPath = Path.Combine(WorkplaceLayout.Temp, draftName);

            File.Copy(fullSource, draftPath, overwrite: true);
            NormalizeDraftFileAttributes(draftPath);

            _targetPath = fullSource;
            _hiddenWorkPath = draftPath;
            _isOpenedFromExisting = true;
            Title = sourceName;
            FilePath = fullSource;
        }

        private string BuildFallbackDraftPath()
        {
            var targetName = Path.GetFileName(_targetPath);
            var draftSeed = string.IsNullOrWhiteSpace(targetName)
                ? "text.draft"
                : targetName + ".draft";
            return WorkplaceLayout.BuildProcessTextHiddenPath(draftSeed);
        }

        private static void NormalizeDraftFileAttributes(string path)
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

        private static string NormalizeExtension(string? ext)
        {
            if (string.IsNullOrWhiteSpace(ext))
            {
                return ".md";
            }

            var trimmed = ext.Trim();
            if (!trimmed.StartsWith('.'))
            {
                trimmed = "." + trimmed;
            }

            return trimmed.Length < 2 ? ".md" : trimmed;
        }
    }
}
