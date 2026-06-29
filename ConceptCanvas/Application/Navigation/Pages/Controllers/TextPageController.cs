using System.IO;
using ConceptCanvas.Domain.Pages.Contracts;
using ConceptCanvas.Application.Navigation.Pages.DataSources;
using ConceptCanvas.Domain.Pages.Models;
using ConceptCanvas.Domain.Text;
using ConceptCanvas.Infrastructure.Storage;
using ConceptCanvas.Presentation.Pages;

namespace ConceptCanvas.Application.Navigation.Pages.Controllers
{
    public sealed class TextPageController : PageControllerBase, IPageSaveSupport, ITextPageContent, ITextPagePaginationSettings
    {
        private readonly TextPageDataSource _dataSource;
        private readonly PageOpenOptions? _options;
        private TextPageDocument _document = new(string.Empty);

        private string _title = "Text Page";
        private string _filePath = string.Empty;
        private string _content = string.Empty;
        private string _status = "Created";
        private bool _isPaginationEnabled = true;

        private string _hiddenWorkPath = string.Empty;
        private string _targetPath = string.Empty;
        private bool _isOpenedFromExisting;

        public TextPageController(Guid pageId, PageState state, TextPageDataSource dataSource, PageOpenOptions? options)
            : base(pageId, state, new TextPageView(), "TextPage")
        {
            _dataSource = dataSource;
            _options = options;
            BindViewDataContext(this);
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

        public string Content
        {
            get => _content;
            set
            {
                var normalized = TextNormalization.NormalizeLineEndings(value);
                if (_content == normalized)
                {
                    return;
                }

                var mutation = _document.ReplaceFromExternalText(normalized);
                if (!mutation.HasChanges)
                {
                    return;
                }

                _content = _document.Content;
                State.IsSaved = false;
                State.LastModifiedTime = DateTime.Now;
                NotifyPropertyChanged(nameof(Content));
                Status = "Editing (unsaved)";
            }
        }

        public string Status
        {
            get => _status;
            private set { _status = value; NotifyPropertyChanged(nameof(Status)); }
        }

        public bool IsPaginationEnabled
        {
            get => _isPaginationEnabled;
            set
            {
                if (_isPaginationEnabled == value)
                {
                    return;
                }

                _isPaginationEnabled = value;
                NotifyPropertyChanged(nameof(IsPaginationEnabled));
            }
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
            _document = new TextPageDocument(loaded);
            _content = _document.Content;
            NotifyPropertyChanged(nameof(Content));

            Status = _isOpenedFromExisting
                ? "Opened with recovery draft copy"
                : "New recovery draft in process workspace";

            State.IsSaved = false;
            State.Path = _targetPath;
            State.LastModifiedTime = null;
        }

        public async Task SaveAsync()
        {
            if (string.IsNullOrWhiteSpace(_hiddenWorkPath) || string.IsNullOrWhiteSpace(_targetPath))
            {
                return;
            }

            var draftRelocated = false;
            try
            {
                await _dataSource.SaveTextAsync(_hiddenWorkPath, _document.Content);
            }
            catch (UnauthorizedAccessException)
            {
                var fallbackDraftPath = BuildFallbackDraftPath();
                await _dataSource.SaveTextAsync(fallbackDraftPath, _document.Content);
                _hiddenWorkPath = fallbackDraftPath;
                draftRelocated = true;
            }

            await _dataSource.SaveTextAsync(_targetPath, _document.Content);

            Title = Path.GetFileName(_targetPath);
            Status = draftRelocated
                ? "Saved (recovery draft relocated)"
                : "Saved (recovery draft kept)";

            State.IsSaved = true;
            State.LastModifiedTime = DateTime.Now;
            State.Path = _targetPath;
            FilePath = _targetPath;
        }

        protected override Task OnActivateAsync()
        {
            if (!State.IsSaved)
            {
                Status = "Active (unsaved)";
            }
            return Task.CompletedTask;
        }

        protected override Task OnDeactivateAsync()
        {
            if (!State.IsSaved)
            {
                Status = "Inactive (unsaved)";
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
            var finalPath = WorkplaceLayout.BuildDefaultStorageFilePath(displayFileName);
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
                return ".txt";
            }

            var trimmed = ext.Trim();
            if (!trimmed.StartsWith('.'))
            {
                trimmed = "." + trimmed;
            }

            return trimmed.Length < 2 ? ".txt" : trimmed;
        }
    }
}
