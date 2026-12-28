using System.ComponentModel;

namespace ConceptCanvas.Workspace
{
    public class PageManager : IPageManager
    {
        private readonly IPageFactory _factory;
        private sealed record PageEntry(IPageController Controller, PageState State);
        private readonly Dictionary<Guid, PageEntry> _pages = new();

        private Guid? _currentPageId;
        private object? _currentPage;

        public object? CurrentPage
        {
            get => _currentPage;
            private set
            {
                if (!ReferenceEquals(_currentPage, value))
                {
                    _currentPage = value;
                    PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(CurrentPage)));
                }
            }
        }

        public event PropertyChangedEventHandler? PropertyChanged;

        public PageManager(IPageFactory factory)
        {
            _factory = factory ?? throw new ArgumentNullException(nameof(factory));
        }

        public async Task<Guid> CreateAsync(PageDefinition definition, PageOpenOptions? options = null)
        {
            var pageId = CreateUniquePageId();
            var state = CreateInitialState(definition, options);

            IPageController controller = _factory.Create(definition, pageId, state, options);
            try
            {
                await controller.InitializeAsync();
            }
            catch
            {
                try
                {
                    await controller.DisposeAsync();
                }
                catch
                {
                    // Best-effort cleanup. Keep original initialization exception.
                }

                throw;
            }

            _pages.Add(pageId, new PageEntry(controller, state));
            return pageId;
        }

        public async Task ActivateAsync(Guid pageId)
        {
            if (!_pages.TryGetValue(pageId, out var next))
            {
                return;
            }

            if (_currentPageId.HasValue && _currentPageId.Value != pageId &&
                _pages.TryGetValue(_currentPageId.Value, out var previous))
            {
                await previous.Controller.DeactivateAsync();
            }

            await next.Controller.ActivateAsync();

            var state = next.State;
            state.VisitCount++;
            state.ActivityLevel = Math.Min(100, state.ActivityLevel + 1);
            state.LastAccessTime = DateTime.Now;

            _currentPageId = pageId;
            CurrentPage = next.Controller.View;
        }

        public async Task DeactivateCurrentAsync()
        {
            if (_currentPageId is Guid id && _pages.TryGetValue(id, out var entry))
                await entry.Controller.DeactivateAsync();
            _currentPageId = null;
            CurrentPage = null;
        }

        public async Task ReleaseAsync(Guid pageId)
        {
            if (!_pages.TryGetValue(pageId, out var entry))
            {
                return;
            }

            if (_currentPageId == pageId) await DeactivateCurrentAsync();

            await entry.Controller.DisposeAsync();

            _pages.Remove(pageId);
        }

        public bool TryGetState(Guid pageId, out PageState? state)
        {
            state = _pages.GetValueOrDefault(pageId)?.State;
            return state != null;
        }

        public bool TryGetController(Guid pageId, out IPageController? controller)
        {
            controller = _pages.GetValueOrDefault(pageId)?.Controller;
            return controller != null;
        }

        private static PageState CreateInitialState(PageDefinition definition, PageOpenOptions? options)
        {
            var state = new PageState
            {
                CreatedTime = DateTime.Now,
                LastModifiedTime = null,
                LastAccessTime = null,
                IsSaved = true,
                AppNotes = $"Type={definition.Type}",
                ActivityLevel = 0,
                VisitCount = 0
            };

            if (definition.Type is PageType.text or PageType.canvas)
            {
                if (!string.IsNullOrWhiteSpace(options?.SourceFilePath))
                {
                    state.Path = options.SourceFilePath;
                }
            }

            return state;
        }

        private Guid CreateUniquePageId()
        {
            Guid id;
            do
            {
                id = Guid.NewGuid();
            } while (_pages.ContainsKey(id));

            return id;
        }
    }
}
