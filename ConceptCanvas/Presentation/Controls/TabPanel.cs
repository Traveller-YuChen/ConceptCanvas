using ConceptCanvas.Domain.Tabs.Models;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Threading;
using Point = System.Windows.Point;
using Size = System.Windows.Size;

namespace ConceptCanvas.Presentation.Controls
{
    public class TabPanel : Panel
    {
        // -------- 布局缓存 ----------
        private readonly Dictionary<UIElement, TabLayoutInfo> _layoutCache = new();
        private readonly List<List<TabLayoutInfo>> _rows = new();

        // -------- 拖拽状态变量 ----------
        private bool _isDragging;
        private TabItemModel? _draggingTab;
        private Point _dragStart;
        private int _lastTargetIndex = -1;
        private double _lastDesiredHeight = double.NaN;
        private bool _ownerLayoutInvalidationQueued;

        // ---------面板UI配置参数-----------
        public bool IsMultiLine { get; set; } = true;
        public int MaxDisplayRowsMultiLine { get; set; } = 2;
        public double TabHeight { get; set; } = 32;
        public double MinTabWidth { get; set; } = 60;
        public double MaxTabWidth { get; set; } = 300;
        public double TabHorizontalSpacing { get; set; } = 10;
        public double TabVerticalSpacing { get; set; } = 0;

        // --------- 计算字段 ------------
        public int MaxDisplayRows => IsMultiLine ? MaxDisplayRowsMultiLine : 1;
        public int CurrentDisplayRows => Math.Min(MaxDisplayRows, _currentMaxRowIndex + 1);
        private double RowPitch => _rowHeight + TabVerticalSpacing;

        private int _firstDisplayRow;
        private int _currentMaxRowIndex;
        private double _rowHeight;

        public int FirstDisplayRow
        {
            get => _firstDisplayRow;
            set
            {
                int maxStartRow = Math.Max(0, _currentMaxRowIndex - CurrentDisplayRows + 1);
                int newValue = Math.Max(0, Math.Min(value, maxStartRow));

                if (_firstDisplayRow != newValue)
                {
                    _firstDisplayRow = newValue;
                    InvalidateArrange();
                }
            }
        }

        /// ===== 依赖属性 =====
        public TabStrip? Owner
        {
            get => GetValue(OwnerProperty) as TabStrip;
            set => SetValue(OwnerProperty, value);
        }

        public static readonly DependencyProperty OwnerProperty =
            DependencyProperty.Register(
                nameof(Owner),
                typeof(TabStrip),
                typeof(TabPanel),
                new PropertyMetadata(null, OnOwnerChanged));


        // ===== 回调函数 =======
        private static void OnOwnerChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
        {
            if (d is TabPanel panel && e.NewValue is TabStrip owner)
            {
                owner.AttachPanel(panel);
            }
        }

        // ===== 测算布局 =====
        protected override Size MeasureOverride(Size availableSize)
        {
            double maxWidth = double.IsInfinity(availableSize.Width) ? 800 : availableSize.Width;

            _rowHeight = TabHeight;
            _layoutCache.Clear();
            _rows.Clear();
            _currentMaxRowIndex = 0;

            double x = 0;
            int rowIndex = 0;
            int childIndex = 0;

            _rows.Add(new List<TabLayoutInfo>());

            foreach (UIElement child in InternalChildren)
            {
                if (child == null) continue;

                child.Measure(new Size(double.PositiveInfinity, _rowHeight));
                double width = Math.Max(MinTabWidth, Math.Min(MaxTabWidth, child.DesiredSize.Width));

                if (x > 0 && x + width > maxWidth)
                {
                    x = 0;
                    rowIndex++;
                    _rows.Add(new List<TabLayoutInfo>());
                }

                var info = new TabLayoutInfo
                {
                    Element = child,
                    Bounds = new Rect(x, rowIndex * RowPitch, width, _rowHeight),
                    RowIndex = rowIndex,
                    Index = childIndex++
                };

                _layoutCache[child] = info;
                _rows[rowIndex].Add(info);

                x += width + TabHorizontalSpacing;
            }

            _currentMaxRowIndex = rowIndex;
            double desiredHeight = GetDisplayHeight(CurrentDisplayRows);
            NotifyOwnerIfDesiredHeightChanged(desiredHeight);

            return new Size(availableSize.Width, desiredHeight);
        }

        // ===== 安排布局 ======
        protected override Size ArrangeOverride(Size finalSize)
        {
            UpdateFirstDisplayRowAfterChange();
            foreach (UIElement child in InternalChildren)
            {
                if (!_layoutCache.TryGetValue(child, out var info))
                    continue;

                if (info.RowIndex < _firstDisplayRow ||
                    info.RowIndex >= _firstDisplayRow + CurrentDisplayRows)
                {
                    child.Arrange(new Rect(0, 0, 0, 0));
                    continue;
                }

                double y = (info.RowIndex - _firstDisplayRow) * RowPitch;
                child.Arrange(new Rect(info.Bounds.X, y, info.Bounds.Width, _rowHeight));
            }

            return new Size(finalSize.Width, GetDisplayHeight(CurrentDisplayRows));
        }

        // ===== 拖拽命中（居于边界的命中） =====
        public int? GetInsertIndex(Point pointer)
        {
            if (_rows.Count == 0) return null;

            double globalY = pointer.Y + _firstDisplayRow * RowPitch;
            
            int row = (int)(globalY / RowPitch);
            if (row < 0 || row >= _rows.Count)
                return null;

            var rowItems = _rows[row];
            if (rowItems.Count == 0) return null;

            double x = pointer.X;
            var firstItem = rowItems[0];
            var lastItem = rowItems[^1];

            if (x <= firstItem.Left)
            {
                return firstItem.Index;
            }

            foreach (var info in rowItems)
            {
                if (x >= info.Left && x <= info.Right)
                {
                    return info.Index;
                }
            }

            if (x >= lastItem.Right)
            {
                if (row < _rows.Count - 1 && _rows[row + 1].Count > 0)
                {
                    return _rows[row + 1][0].Index;
                }

                return lastItem.Index;
            }

            return null;
        }

        // 拖拽开始
        internal void BeginDrag(TabItemModel tab, Point startPoint)
        {
            _draggingTab = tab;
            _dragStart = startPoint;
            _isDragging = false;
            _lastTargetIndex = -1;
        }

        // 判定和实施拖动
        internal void DragTo(Point pointer)
        {
            if (_draggingTab == null || Owner?.Manager == null) return;

            Vector delta = pointer - _dragStart;
            if (!_isDragging)
            {
                if (Math.Abs(delta.X) < SystemParameters.MinimumHorizontalDragDistance &&
                    Math.Abs(delta.Y) < SystemParameters.MinimumVerticalDragDistance)
                    return;

                _isDragging = true;
            }

            AutoScrollDuringDrag(pointer);

            int? targetIndex = GetInsertIndex(pointer);
            if (!targetIndex.HasValue) return;

            int fromIndex = Owner.Manager.IndexOf(_draggingTab);
            if (fromIndex < 0) return;

            int moveIndex = targetIndex.Value;

            if (moveIndex != fromIndex && moveIndex != _lastTargetIndex)
            {
                Owner.Manager.MoveTab(fromIndex, moveIndex);
                _lastTargetIndex = moveIndex;
            }
        }

        // 结束拖拽
        internal void EndDrag()
        {
            _draggingTab = null;
            _isDragging = false;
            _lastTargetIndex = -1;
        }

        
        // 鼠标滚轮滚动标签栏（鼠标位于面板上，且未按下Ctrl键时滚动鼠标滚轮）
        protected override void OnMouseWheel(MouseWheelEventArgs e)
        {
            base.OnMouseWheel(e);
            Owner?.NotifyWheelInteraction();

            if (!CanScrollRows())
                return;

            if (e.Delta > 0)
                FirstDisplayRow--;
            else
                FirstDisplayRow++;

            e.Handled = true;
        }

        // 同步更新面板第一行索引
        private void UpdateFirstDisplayRowAfterChange()
        {
            int maxStartRow = Math.Max(0, _currentMaxRowIndex - CurrentDisplayRows + 1);
            FirstDisplayRow = Math.Min(FirstDisplayRow, maxStartRow); // 保证不超出范围
        }

        private void NotifyOwnerIfDesiredHeightChanged(double desiredHeight)
        {
            if (Math.Abs(desiredHeight - _lastDesiredHeight) < double.Epsilon)
                return;

            _lastDesiredHeight = desiredHeight;
            QueueOwnerLayoutInvalidation();
        }

        private double GetDisplayHeight(int rowCount)
        {
            if (rowCount <= 0)
                return 0;

            return rowCount * _rowHeight + Math.Max(0, rowCount - 1) * TabVerticalSpacing;
        }

        private void QueueOwnerLayoutInvalidation()
        {
            if (_ownerLayoutInvalidationQueued || Owner == null)
                return;

            _ownerLayoutInvalidationQueued = true;
            Dispatcher.BeginInvoke(DispatcherPriority.Loaded, new Action(() =>
            {
                _ownerLayoutInvalidationQueued = false;
                Owner?.InvalidateMeasure();
                Owner?.InvalidateArrange();
            }));
        }

        private bool CanScrollRows() => _rows.Count > CurrentDisplayRows;

        // 拖拽时自动滚动面板
        private void AutoScrollDuringDrag(Point pointer)
        {
            if (!CanScrollRows())
                return;

            const double edgeThreshold = 14.0;

            if (pointer.Y <= edgeThreshold)
            {
                FirstDisplayRow--;
                return;
            }

            if (pointer.Y >= Math.Max(0, ActualHeight - edgeThreshold))
            {
                FirstDisplayRow++;
            }
        }

        // 确保 Ctrl + 滚轮 滚动选中标签或新建的标签时，被选中的标签处于可见区域
        internal bool EnsureTabVisible(TabItemModel tab)
        {
            if (Owner == null || tab == null) return false;
            if (Owner.ItemContainerGenerator.ContainerFromItem(tab) is not UIElement element) return false;
            if (!_layoutCache.TryGetValue(element, out var info)) return false;

            int visibleTop = FirstDisplayRow;
            int visibleBottomExclusive = FirstDisplayRow + CurrentDisplayRows;

            if (info.RowIndex < visibleTop)
            {
                FirstDisplayRow = info.RowIndex;
                return true;
            }

            if (info.RowIndex >= visibleBottomExclusive)
            {
                FirstDisplayRow = info.RowIndex - CurrentDisplayRows + 1;
                return true;
            }

            return false;
        }
    }


    /// 单个 Tab 的布局信息（测算产物）
    public class TabLayoutInfo
    {
        public UIElement Element { get; set; } = null!;
        public Rect Bounds { get; set; }
        public int RowIndex { get; set; }
        public int Index { get; set; }

        public double Left => Bounds.Left;
        public double Right => Bounds.Right;
        public double Top => Bounds.Top;
        public double Bottom => Bounds.Bottom;
    }
}

