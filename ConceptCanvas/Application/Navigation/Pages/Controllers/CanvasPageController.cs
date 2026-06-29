using ConceptCanvas.Application.Navigation.Pages.DataSources;
using ConceptCanvas.Domain.Pages.Models;
using ConceptCanvas.Infrastructure.Storage;
using ConceptCanvas.Presentation.Pages;

namespace ConceptCanvas.Application.Navigation.Pages.Controllers
{
    public sealed class CanvasPageController : PageControllerBase
    {
        private readonly CanvasPageDataSource _dataSource;
        private readonly PageOpenOptions? _options;
        private string _title = "Canvas Page";
        private string _summary = "Waiting to load mock blocks...";

        public CanvasPageController(Guid pageId, PageState state, CanvasPageDataSource dataSource, PageOpenOptions? options)
            : base(pageId, state, new CanvasPageView(), "CanvasPage")
        {
            _dataSource = dataSource;
            _options = options;
            BindViewDataContext(this);
        }

        public string Title
        {
            get => _title;
            private set
            {
                _title = value;
                NotifyPropertyChanged(nameof(Title));
            }
        }

        public string Summary
        {
            get => _summary;
            private set
            {
                _summary = value;
                NotifyPropertyChanged(nameof(Summary));
            }
        }

        public System.Collections.ObjectModel.ObservableCollection<CanvasBlockItem> Blocks { get; } = new();

        protected override async Task OnInitializeAsync()
        {
            WorkplaceLayout.EnsureCreated();
            var canvasName = string.IsNullOrWhiteSpace(_options?.DisplayName) ? $"canvas-{PageId:N}" : _options!.DisplayName!;
            var canvasDir = WorkplaceLayout.BuildCanvasProcessDirectory(canvasName);
            State.Path = canvasDir;

            var blocks = await _dataSource.LoadBlocksAsync(PageId);
            Blocks.Clear();
            foreach (var block in blocks)
            {
                Blocks.Add(block);
            }

            Summary = $"Loaded {Blocks.Count} mock blocks. Files are under: {canvasDir}";
        }

        protected override Task OnActivateAsync()
        {
            Summary = $"Canvas is active. Blocks: {Blocks.Count}";
            return Task.CompletedTask;
        }

        protected override Task OnDeactivateAsync()
        {
            Summary = "Canvas is inactive. Cached data is kept.";
            return Task.CompletedTask;
        }

        protected override Task OnDisposeAsync()
        {
            _dataSource.Unload();
            Blocks.Clear();
            Summary = "Canvas has been disposed.";
            return Task.CompletedTask;
        }
    }
}



