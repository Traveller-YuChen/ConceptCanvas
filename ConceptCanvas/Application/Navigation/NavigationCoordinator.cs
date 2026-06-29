using ConceptCanvas.Application.Navigation.Pages.Controllers;
using ConceptCanvas.Application.Navigation.Tabs.Controllers;
using ConceptCanvas.Domain.Pages.Contracts;
using ConceptCanvas.Domain.Pages.Models;
using ConceptCanvas.Domain.Tabs.Models;
using System.Linq;
using System.Threading;

namespace ConceptCanvas.Application.Navigation
{
    public class NavigationCoordinator
    {
        public TabManager TabManager { get; }
        public IPageManager PageManager { get; }
        private readonly SemaphoreSlim _mutationGate = new(1, 1);

        public NavigationCoordinator(TabManager tabManager, IPageManager pageManager)
        {
            TabManager = tabManager ?? throw new ArgumentNullException(nameof(tabManager));
            PageManager = pageManager ?? throw new ArgumentNullException(nameof(pageManager));
        }

        public async Task<TabItemModel> OpenPageAsync(PageDefinition definition, string? title = null, PageOpenOptions? options = null)
        {
            if (definition == null) throw new ArgumentNullException(nameof(definition));

            await _mutationGate.WaitAsync();
            try
            {
                var openOptions = options ?? new PageOpenOptions();
                if (string.IsNullOrWhiteSpace(openOptions.DisplayName))
                {
                    openOptions.DisplayName = title;
                }

                if (definition.IsUnique)
                {
                    var existing = TabManager.Tabs.FirstOrDefault(tab => tab.Definition.Type == definition.Type);
                    if (existing != null)
                    {
                        await SelectTabAsync(existing);
                        return existing;
                    }
                }

                Guid pageId = await PageManager.CreateAsync(definition, openOptions);
                var tab = TabManager.AddTab(definition, pageId, title ?? string.Empty);
                await PageManager.ActivateAsync(pageId);
                return tab;
            }
            finally
            {
                _mutationGate.Release();
            }
        }

        public async Task SelectTabAsync(TabItemModel tab)
        {
            if (tab == null) return;

            TabManager.SelectTab(tab);
            await PageManager.ActivateAsync(tab.PageId);
        }

        public async Task CloseTabAsync(TabItemModel tab)
        {
            if (tab == null) return;

            await _mutationGate.WaitAsync();
            try
            {
                TabManager.CloseTab(tab);
                await PageManager.ReleaseAsync(tab.PageId);

                if (TabManager.SelectedItem != null)
                {
                    await PageManager.ActivateAsync(TabManager.SelectedItem.PageId);
                }
            }
            finally
            {
                _mutationGate.Release();
            }
        }
    }
}