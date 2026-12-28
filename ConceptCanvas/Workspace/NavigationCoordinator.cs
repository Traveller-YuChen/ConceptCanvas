using ConceptCanvas.Tabs;
using System.Linq;
using System.Threading;

namespace ConceptCanvas.Workspace
{
    public class NavigationCoordinator
    {
        public TabManager TabManager { get; }
        public IPageManager PageManager { get; }
        private readonly SemaphoreSlim _mutationGate = new(1, 1);

        private readonly Dictionary<TabItemModel, Action> _detached = new();
        internal IEnumerable<TabItemModel> OpenPages => TabManager.Tabs.Concat(_detached.Keys);
        internal bool IsChangingPages => _mutationGate.CurrentCount == 0;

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

                // 在串行区内判断，快速重复打开也只能创建一个标签。
                if (definition.Type is PageType.canvas or PageType.text &&
                    !string.IsNullOrWhiteSpace(openOptions.SourceFilePath))
                {
                    string path = System.IO.Path.GetFullPath(openOptions.SourceFilePath);
                    var opened = OpenPages.FirstOrDefault(tab => tab.Definition.Type == definition.Type &&
                        PageManager.TryGetState(tab.PageId, out var state) &&
                        string.Equals(state?.Path, path, StringComparison.OrdinalIgnoreCase));
                    if (opened != null)
                    {
                        await SelectTabAsync(opened);
                        return opened;
                    }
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

                // 两个尚未落盘的同名草稿也要分配不同路径。
                bool draft = definition.Type == PageType.text && string.IsNullOrWhiteSpace(openOptions.SourceFilePath);
                if (draft)
                {
                    openOptions.ReservedTextPaths = new(StringComparer.OrdinalIgnoreCase);
                    foreach (var item in OpenPages)
                        if (PageManager.TryGetState(item.PageId, out var current) && current != null)
                            openOptions.ReservedTextPaths.Add(current.Path);
                }
                Guid pageId = await PageManager.CreateAsync(definition, openOptions);
                if (draft && PageManager.TryGetState(pageId, out var created) && created != null)
                    title = System.IO.Path.GetFileName(created.Path);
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

            if (_detached.TryGetValue(tab, out var focus))
            {
                focus();
                return;
            }
            if (!TabManager.Tabs.Contains(tab)) return;
            TabManager.SelectTab(tab);
            await PageManager.ActivateAsync(tab.PageId);
        }

        // Move the existing tab and controller. Only a real close releases the page.
        internal async Task DetachTextAsync(TabItemModel tab, Action focus)
        {
            await _mutationGate.WaitAsync();
            try
            {
                if (tab.Definition != PageDefinition.Text || tab != TabManager.SelectedItem)
                    throw new InvalidOperationException("只能分离当前文本页。");
                _detached.Add(tab, focus);
                TabManager.CloseTab(tab);
                if (TabManager.SelectedItem is { } next) await PageManager.ActivateAsync(next.PageId);
                else await PageManager.DeactivateCurrentAsync();
            }
            finally { _mutationGate.Release(); }
        }

        internal async Task RestoreTextAsync(TabItemModel tab, int index)
        {
            await _mutationGate.WaitAsync();
            try
            {
                if (!_detached.Remove(tab)) return;
                TabManager.Restore(tab, index);
                await PageManager.ActivateAsync(tab.PageId);
            }
            finally { _mutationGate.Release(); }
        }

        internal Task ReleaseTextAsync(TabItemModel tab) =>
            _detached.Remove(tab) ? PageManager.ReleaseAsync(tab.PageId) : Task.CompletedTask;

        public async Task CloseTabAsync(TabItemModel tab)
        {
            if (tab == null) return;

            await _mutationGate.WaitAsync();
            try
            {
                if (!TabManager.Tabs.Contains(tab)) return;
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