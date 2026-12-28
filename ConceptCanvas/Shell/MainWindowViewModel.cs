using ConceptCanvas.CanvasEditor;
using ConceptCanvas.Tabs;
using ConceptCanvas.Workspace;
using System.ComponentModel;
using System.IO;

namespace ConceptCanvas.Shell
{
    public sealed class MainWindowViewModel : INotifyPropertyChanged
    {
        public event PropertyChangedEventHandler? PropertyChanged;

        public TabManager TabManager { get; }
        public IPageManager PageManager { get; }
        public NavigationCoordinator Navigation { get; }

        internal string? ProjectRoot { get; private set; }
        internal event Action? ProjectChanged;

        internal void SetProject(string root)
        {
            if (string.Equals(ProjectRoot, root, StringComparison.OrdinalIgnoreCase)) return;
            ProjectRoot = root;
            ProjectChanged?.Invoke();
        }

        internal TabItemModel? LastCanvas { get; private set; }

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

            return OpenPageAsync(PageDefinition.StartPage, "主页");
        }

        public Task OpenPageAsync(PageDefinition definition, string title, PageOpenOptions? options = null)
        {
            return Navigation.OpenPageAsync(definition, title, options);
        }

        public TabItemModel? FindCanvas(string path) => TabManager.Tabs.FirstOrDefault(tab =>
            tab.Definition.Type == PageType.canvas && PageManager.TryGetState(tab.PageId, out var state) &&
            string.Equals(state?.Path, path, StringComparison.OrdinalIgnoreCase));

        public Task OpenLocalFileAsync(string filePath)
        {
            if (!filePath.EndsWith(CanvasFile.Extension, StringComparison.OrdinalIgnoreCase))
                return OpenTextFileAsync(filePath);

            string path = Path.GetFullPath(filePath);
            return OpenPageAsync(PageDefinition.Canvas, Path.GetFileNameWithoutExtension(path),
                new PageOpenOptions { SourceFilePath = path });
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
                if (CurrentPage is CanvasPageView && TabManager.SelectedItem is { Definition.Type: PageType.canvas } tab)
                    LastCanvas = tab;
                PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(CurrentPage)));
            }
        }
    }
}
