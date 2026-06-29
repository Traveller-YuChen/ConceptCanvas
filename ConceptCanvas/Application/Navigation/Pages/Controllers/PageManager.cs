using ConceptCanvas.Domain.Pages.Models;
using ConceptCanvas.Domain.Pages.Contracts;
using System.ComponentModel;

namespace ConceptCanvas.Application.Navigation.Pages.Controllers
{
    public class PageManager : IPageManager
    {
        private readonly IPageFactory _factory;
        private readonly Dictionary<Guid, IPageController> _controllers = new();
        private readonly Dictionary<Guid, PageState> _states = new();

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
            var state = CreateInitialState(definition, pageId, options);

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

            _controllers[pageId] = controller;
            _states[pageId] = state;
            return pageId;
        }

        public async Task ActivateAsync(Guid pageId)
        {
            if (!_controllers.TryGetValue(pageId, out var nextController))
            {
                return;
            }

            if (_currentPageId.HasValue && _currentPageId.Value != pageId &&
                _controllers.TryGetValue(_currentPageId.Value, out var previousController))
            {
                await previousController.DeactivateAsync();
            }

            await nextController.ActivateAsync();

            if (_states.TryGetValue(pageId, out var state))
            {
                state.VisitCount++;
                state.ActivityLevel = Math.Min(100, state.ActivityLevel + 1);
                state.LastAccessTime = DateTime.Now;
            }

            _currentPageId = pageId;
            CurrentPage = nextController.View;
        }

        public async Task ReleaseAsync(Guid pageId)
        {
            if (!_controllers.TryGetValue(pageId, out var controller))
            {
                return;
            }

            if (_currentPageId == pageId)
            {
                await controller.DeactivateAsync();
                _currentPageId = null;
                CurrentPage = null;
            }

            await controller.DisposeAsync();

            _controllers.Remove(pageId);
            _states.Remove(pageId);
        }

        public bool TryGetState(Guid pageId, out PageState? state)
        {
            if (_states.TryGetValue(pageId, out var found))
            {
                state = found;
                return true;
            }

            state = null;
            return false;
        }

        public bool TryGetController(Guid pageId, out IPageController? controller)
        {
            if (_controllers.TryGetValue(pageId, out var found))
            {
                controller = found;
                return true;
            }

            controller = null;
            return false;
        }

        private static PageState CreateInitialState(PageDefinition definition, Guid pageId, PageOpenOptions? options)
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

            if (definition.Type == PageType.text)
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
            } while (_controllers.ContainsKey(id));

            return id;
        }
    }
}