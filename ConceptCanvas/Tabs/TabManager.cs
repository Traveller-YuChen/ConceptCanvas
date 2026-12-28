using ConceptCanvas.Workspace;
using System.Collections.ObjectModel;
using System.Collections.Specialized;
using System.ComponentModel;

namespace ConceptCanvas.Tabs
{
    /// <summary>
    /// 鏍囩绯荤粺绠＄悊鍣?    /// - 璐熻矗 TabList 鎿嶄綔
    /// - 鎷栨嫿浜嬩欢鐢?TabPanel 璁＄畻绱㈠紩锛孧anager 鍙鐞?Move
    /// - 涓嶅鐞嗛〉闈㈣仈鍔ㄤ笌 UI 甯冨眬
    /// </summary>
    public class TabManager : INotifyPropertyChanged
    {
        private readonly TabList _list;

        public event PropertyChangedEventHandler? PropertyChanged;

        public ReadOnlyObservableCollection<TabItemModel> Tabs { get; }
        public TabItemModel? SelectedItem => _list.SelectedItem;
        public int Count => _list.Tabs.Count;
        public bool HasTabs => _list.Tabs.Count > 0;

        public TabManager(TabList list)
        {
            _list = list ?? throw new ArgumentNullException(nameof(list));
            Tabs = new ReadOnlyObservableCollection<TabItemModel>(_list.Tabs);

            _list.PropertyChanged += OnListPropertyChanged;
            _list.Tabs.CollectionChanged += OnTabsCollectionChanged;
        }

        public TabItemModel AddTab(PageDefinition definition, Guid pageId, string? title = null)
        {
            var tab = new TabItemModel(definition, pageId, title ?? string.Empty);
            _list.Add(tab);
            return tab;
        }

        internal void Restore(TabItemModel tab, int index) => _list.Restore(tab, index);

        public void CloseTab(TabItemModel tab)
        {
            if (tab == null) return;

            _list.Remove(tab);
        }

        public void SelectTab(TabItemModel tab)
        {
            if (tab == null) return;

            _list.Select(tab);
        }

        public void PinTab(TabItemModel tab) => _list.Pin(tab);

        public void UnpinTab(TabItemModel tab) => _list.Unpin(tab);

        public int IndexOf(TabItemModel tab)
        {
            if (tab == null) return -1;
            return _list.Tabs.IndexOf(tab);
        }

        public TabItemModel? GetTabAt(int index)
        {
            if (index < 0 || index >= _list.Tabs.Count) return null;
            return _list.Tabs[index];
        }

        public void MoveTab(int oldIndex, int newIndex) => _list.Move(oldIndex, newIndex);

        public void DragTo(int targetIndex)
        {
            if (_list.SelectedItem == null) return;
            int currentIndex = _list.Tabs.IndexOf(_list.SelectedItem);
            if (currentIndex == -1 || currentIndex == targetIndex) return;

            _list.Move(currentIndex, targetIndex);
        }

        private void OnListPropertyChanged(object? sender, PropertyChangedEventArgs e)
        {
            if (e.PropertyName == nameof(TabList.SelectedItem))
            {
                PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(SelectedItem)));
            }
        }

        private void OnTabsCollectionChanged(object? sender, NotifyCollectionChangedEventArgs e)
        {
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Count)));
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(HasTabs)));
        }
    }
}

