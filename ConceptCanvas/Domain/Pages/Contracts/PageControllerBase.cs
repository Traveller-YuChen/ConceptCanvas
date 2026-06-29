using ConceptCanvas.Domain.Pages.Contracts;
using ConceptCanvas.Domain.Pages.Models;
using System.ComponentModel;
using System.Windows;

namespace ConceptCanvas.Application.Navigation.Pages.Controllers
{
    public abstract class PageControllerBase : IPageController, INotifyPropertyChanged
    {
        private readonly string _displayName;
        private bool _isInitialized;
        private bool _isDisposed;

        protected PageControllerBase(Guid pageId, PageState state, object view, string displayName)
        {
            PageId = pageId;
            State = state ?? throw new ArgumentNullException(nameof(state));
            View = view ?? throw new ArgumentNullException(nameof(view));
            _displayName = displayName;
        }

        public event PropertyChangedEventHandler? PropertyChanged;

        protected PageState State { get; }
        public Guid PageId { get; }
        public object View { get; }

        public async Task InitializeAsync()
        {
            if (_isDisposed || _isInitialized) return;

            LogLifecycle("InitializeAsync");
            await OnInitializeAsync();
            _isInitialized = true;
        }

        public async Task ActivateAsync()
        {
            if (_isDisposed) return;
            if (!_isInitialized)
            {
                await InitializeAsync();
            }

            LogLifecycle("ActivateAsync");
            await OnActivateAsync();
        }

        public async Task DeactivateAsync()
        {
            if (_isDisposed || !_isInitialized) return;

            LogLifecycle("DeactivateAsync");
            await OnDeactivateAsync();
        }

        public async Task DisposeAsync()
        {
            if (_isDisposed) return;

            LogLifecycle("DisposeAsync");
            await OnDisposeAsync();
            _isDisposed = true;
        }

        protected virtual Task OnInitializeAsync() => Task.CompletedTask;
        protected virtual Task OnActivateAsync() => Task.CompletedTask;
        protected virtual Task OnDeactivateAsync() => Task.CompletedTask;
        protected virtual Task OnDisposeAsync() => Task.CompletedTask;

        protected void NotifyPropertyChanged(string propertyName)
        {
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));
        }

        protected void BindViewDataContext(object dataContext)
        {
            if (View is FrameworkElement element)
            {
                element.DataContext = dataContext;
            }
        }

        protected void LogLifecycle(string action)
        {
            string message = $"[PageLifecycle] {DateTime.Now:HH:mm:ss.fff} | {action} | {_displayName} | PageId={PageId}";
            Console.WriteLine(message);
            System.Diagnostics.Debug.WriteLine(message);
        }
    }
}