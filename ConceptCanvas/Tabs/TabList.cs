using System.Collections.ObjectModel;
using System.ComponentModel;

namespace ConceptCanvas.Tabs
{
    public class TabList : INotifyPropertyChanged
    {
        private int _pinnedCount = 0;
        private TabItemModel? _selectedItem;

        public event PropertyChangedEventHandler? PropertyChanged;

        internal ObservableCollection<TabItemModel> Tabs { get; } = new();
        
        internal TabItemModel? SelectedItem
        {
            get => _selectedItem;
            private set
            {
                if (_selectedItem != value)
                {
                    _selectedItem = value;
                    OnPropertyChanged(nameof(SelectedItem));
                }
            }
        }

        public int PinnedCount => _pinnedCount;

        // ================== 公共方法 ==================

        public void Add(TabItemModel tab)
        {
            Tabs.Add(tab);
            Select(tab);
        }

        internal void Restore(TabItemModel tab, int index)
        {
            if (tab.IsPinned)
            {
                Tabs.Insert(Math.Clamp(index, 0, _pinnedCount), tab);
                _pinnedCount++;
                OnPropertyChanged(nameof(PinnedCount));
            }
            else Tabs.Insert(Math.Clamp(index, _pinnedCount, Tabs.Count), tab);
            Select(tab);
        }

        public void Remove(TabItemModel tab)
        {
            int index = Tabs.IndexOf(tab);
            if (index == -1) return;

            bool wasSelected = (SelectedItem == tab);

            Tabs.Remove(tab);

            if (index < _pinnedCount) { _pinnedCount--; OnPropertyChanged(nameof(PinnedCount)); }

            if (wasSelected)
                SelectFallbackTab(index);
        }

        public void Move(int oldIndex, int newIndex)
        {
            if (oldIndex == newIndex) return;
            bool oldPinned = oldIndex < _pinnedCount;
            bool newPinned = newIndex < _pinnedCount;

            if (oldPinned != newPinned) return; // 禁止跨区移动

            Tabs.Move(oldIndex, newIndex);
        }

        public void Select(TabItemModel tab)
        {
            if (!Tabs.Contains(tab)) return;
            SelectedItem = tab;
        }

        public void Pin(TabItemModel tab)
        {
            if (tab.IsPinned) return;

            int oldIndex = Tabs.IndexOf(tab);
            if (oldIndex == -1) return;

            tab.IsPinned = true;
            Tabs.Move(oldIndex, _pinnedCount);
            _pinnedCount++;
            OnPropertyChanged(nameof(PinnedCount));
        }

        public void Unpin(TabItemModel tab)
        {
            if (!tab.IsPinned) return;

            int oldIndex = Tabs.IndexOf(tab);
            if (oldIndex == -1) return;

            tab.IsPinned = false;
            _pinnedCount--;
            OnPropertyChanged(nameof(PinnedCount));
            Tabs.Move(oldIndex, _pinnedCount);
        }

        // ================== 私有方法 ==================

        private void SelectFallbackTab(int removedIndex)
        {
            if (Tabs.Count == 0)
            {
                SelectedItem = null;
                return;
            }

            int newIndex = Math.Min(removedIndex, Tabs.Count - 1);
            SelectedItem = Tabs[newIndex];
        }

        private void OnPropertyChanged(string name)
        {
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
        }
    }
}

