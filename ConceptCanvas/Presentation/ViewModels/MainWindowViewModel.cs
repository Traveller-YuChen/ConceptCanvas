using ConceptCanvas.Application.Navigation;
using ConceptCanvas.Application.Navigation.Pages.Controllers;
using ConceptCanvas.Application.Navigation.Tabs.Controllers;
using ConceptCanvas.Domain.Pages.Contracts;
using ConceptCanvas.Domain.Pages.Models;
using ConceptCanvas.Domain.Tabs.Models;
using System.ComponentModel;
using System.IO;

namespace ConceptCanvas.Presentation.ViewModels
{
    public sealed class MainWindowViewModel : INotifyPropertyChanged
    {
        public event PropertyChangedEventHandler? PropertyChanged;

        public TabManager TabManager { get; }
        public IPageManager PageManager { get; }
        public NavigationCoordinator Navigation { get; }

        public object? CurrentPage => PageManager.CurrentPage;

        public MainWindowViewModel()
        {
            var list = new TabList();
            var pageManager = new PageManager(new DefaultPageFactory());
            var tabManager = new TabManager(list);

            TabManager = tabManager;
            PageManager = pageManager;
            Navigation = new NavigationCoordinator(tabManager, pageManager);

            PageManager.PropertyChanged += OnPageManagerPropertyChanged;
        }

        public Task EnsureStartPageAsync()
        {
            if (TabManager.HasTabs)
            {
                return Task.CompletedTask;
            }

            return OpenPageAsync(PageDefinition.StartPage, "Start");
        }

        public Task OpenPageAsync(PageDefinition definition, string title, PageOpenOptions? options = null)
        {
            return Navigation.OpenPageAsync(definition, title, options);
        }

        public Task OpenTextFileAsync(string filePath)
        {
            if (string.IsNullOrWhiteSpace(filePath))
            {
                return Task.CompletedTask;
            }

            var options = new PageOpenOptions
            {
                DisplayName = Path.GetFileName(filePath),
                SourceFilePath = filePath,
                TextPrefix = Path.GetFileNameWithoutExtension(filePath),
                TextExtension = Path.GetExtension(filePath)
            };

            return OpenPageAsync(PageDefinition.Text, Path.GetFileName(filePath), options);
        }

        public async Task SaveCurrentPageAsync()
        {
            var selected = TabManager.SelectedItem;
            if (selected == null)
            {
                return;
            }

            if (PageManager.TryGetController(selected.PageId, out var controller) && controller is IPageSaveSupport savable)
            {
                await savable.SaveAsync();
            }
        }

        public Task SaveAllPagesAsync()
        {
            return Task.CompletedTask;
        }

        private void OnPageManagerPropertyChanged(object? sender, PropertyChangedEventArgs e)
        {
            if (string.IsNullOrWhiteSpace(e.PropertyName) || e.PropertyName == nameof(IPageManager.CurrentPage))
            {
                PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(CurrentPage)));
            }
        }
    }
}