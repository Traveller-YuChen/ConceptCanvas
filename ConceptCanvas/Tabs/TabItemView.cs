using ConceptCanvas.Workspace;
using System.Collections.ObjectModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using Media = System.Windows.Media;

namespace ConceptCanvas.Tabs
{
    /// <summary>
    /// 标签项视图：负责 tab 交互与信息面板“是否显示”的状态判定。
    /// Popup 实际行为由 TabInfoPopupHost 托管。
    /// </summary>
    public class TabItemView : ContentControl
    {
        public TabManager? Manager { get; set; }
        public TabStrip? OwnerStrip { get; set; }

        // 异构信息项集合：支持文本、路径、动作等扩展类型。
        public ObservableCollection<TabInfoItem> InfoItems { get; } = new ObservableCollection<TabInfoItem>();

        private const int InfoPanelOpenDelayMilliseconds = 250; // 信息弹窗：鼠标停留 250ms 以上才显示，避免频繁闪现。
        private const int InfoPanelCloseDelayMilliseconds = 100; // 信息弹窗：鼠标离开后 100ms 再关闭，允许短暂移入移出而不闪烁。

        private readonly TabInfoPopupHost _infoPopupHost; // 信息面板控制器，负责弹窗的显示逻辑和内容绑定。
        private readonly ICommand _copyPathCommand; // 复制路径命令，绑定在信息面板的“复制路径”按钮上，执行时将当前路径复制到剪贴板。
        private string _currentRawPath = string.Empty; // 当前路径的原始字符串，仅在信息面板中显示，复制时使用。

        static TabItemView()
        {
            DefaultStyleKeyProperty.OverrideMetadata(typeof(TabItemView),
                new FrameworkPropertyMetadata(typeof(TabItemView)));
        }

        public TabItemView()
        {
            _infoPopupHost = new TabInfoPopupHost(this, InfoPanelOpenDelayMilliseconds, InfoPanelCloseDelayMilliseconds);
            _copyPathCommand = new RelayCommand(CopyCurrentPathToClipboard, CanCopyCurrentPath);
            Unloaded += OnControlUnloaded;
            AllowDrop = true;
            DragEnter += (_, e) =>
            {
                if (DataContext is TabItemModel { Definition.Type: PageType.canvas } tab &&
                    ResourceManagement.ResourceDrag.Read(e.Data)?.Image != null)
                    OwnerStrip?.SelectTab(tab);
            };
        }

        #region State DP

        public bool IsSelected
        {
            get => (bool)GetValue(IsSelectedProperty);
            set => SetValue(IsSelectedProperty, value);
        }
        public static readonly DependencyProperty IsSelectedProperty =
            DependencyProperty.Register(nameof(IsSelected), typeof(bool), typeof(TabItemView), new PropertyMetadata(false));

        public bool IsPinned
        {
            get => (bool)GetValue(IsPinnedProperty);
            set => SetValue(IsPinnedProperty, value);
        }
        public static readonly DependencyProperty IsPinnedProperty =
            DependencyProperty.Register(nameof(IsPinned), typeof(bool), typeof(TabItemView));

        public bool IsDragging
        {
            get => (bool)GetValue(IsDraggingProperty);
            set => SetValue(IsDraggingProperty, value);
        }
        public static readonly DependencyProperty IsDraggingProperty =
            DependencyProperty.Register(nameof(IsDragging), typeof(bool), typeof(TabItemView));

        public bool IsHovered
        {
            get => (bool)GetValue(IsHoveredProperty);
            set => SetValue(IsHoveredProperty, value);
        }
        public static readonly DependencyProperty IsHoveredProperty =
            DependencyProperty.Register(nameof(IsHovered), typeof(bool), typeof(TabItemView));

        #endregion

        #region Command Binding

        public ICommand? CloseTabCommand { get; set; }
        public ICommand? PinTabCommand { get; set; }
        public object? CommandParameter { get; set; }

        #endregion

        #region Mouse Events

        protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e)
        {
            _infoPopupHost.RequestClose();
            base.OnMouseLeftButtonDown(e);

            if (DataContext is TabItemModel tab)
            {
                OwnerStrip?.SelectTab(tab);
                OwnerStrip?.NotifyMouseDown(tab, e.GetPosition(OwnerStrip));
                e.Handled = true;
            }
        }

        protected override void OnMouseDown(MouseButtonEventArgs e)
        {
            if (e.ChangedButton == MouseButton.Middle && DataContext is TabItemModel tab && OwnerStrip != null)
            {
                _infoPopupHost.RequestClose();
                OwnerStrip.CloseTab(tab);
                e.Handled = true;
                return;
            }

            base.OnMouseDown(e);
        }

        protected override void OnMouseEnter(MouseEventArgs e)
        {
            IsHovered = true;
            UpdateInfoItems();
            UpdatePopupVisibility();
            base.OnMouseEnter(e);
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            UpdatePopupVisibility();
            base.OnMouseMove(e);
        }

        protected override void OnMouseLeave(MouseEventArgs e)
        {
            IsHovered = false;
            UpdatePopupVisibility();
            base.OnMouseLeave(e);
        }

        /// <summary>
        /// 状态驱动的显示判定入口：所有鼠标状态变化统一走这里。
        /// </summary>
        private void UpdatePopupVisibility()
        {
            bool shouldShow =
                IsMouseOver &&
                InfoItems.Count > 0 &&
                !(OwnerStrip?.ShouldSuppressTabToolTip() ?? false) &&
                !IsPointerOverActionButton();

            if (shouldShow)
            {
                _infoPopupHost.RequestOpen();
            }
            else
            {
                _infoPopupHost.RequestClose();
            }
        }

        /// <summary>
        /// 将 Tab + PageState 映射到可扩展的 InfoItems。
        /// </summary>
        private void UpdateInfoItems()
        {
            InfoItems.Clear();
            _currentRawPath = string.Empty;

            if (DataContext is not TabItemModel tab || OwnerStrip?.PageManager == null)
            {
                _infoPopupHost.BindItems(InfoItems);
                CommandManager.InvalidateRequerySuggested();
                return;
            }

            InfoItems.Add(new TextInfoItem { Text = $"Title: {tab.Title}" });
            InfoItems.Add(new TextInfoItem { Text = $"Type: {tab.Definition.Type}" });
            InfoItems.Add(new TextInfoItem { Text = $"Category: {tab.Definition.Category}" });
            InfoItems.Add(new TextInfoItem { Text = $"PageId: {tab.PageId}" });
            InfoItems.Add(new TextInfoItem { Text = $"Pinned: {(tab.IsPinned ? "Yes" : "No")}" });

            if (OwnerStrip.PageManager.TryGetState(tab.PageId, out var state) && state != null)
            {
                InfoItems.Add(new TextInfoItem { Text = $"Created: {state.CreatedTime:yyyy-MM-dd HH:mm:ss}" });
                InfoItems.Add(new TextInfoItem { Text = $"Visits: {state.VisitCount}" });
                InfoItems.Add(new TextInfoItem { Text = $"Activity: {state.ActivityLevel}" });
                InfoItems.Add(new TextInfoItem { Text = $"Saved: {(state.IsSaved ? "Yes" : "No")}" });

                if (!string.IsNullOrWhiteSpace(state.Path))
                {
                    _currentRawPath = state.Path;
                    InfoItems.Add(new PathInfoItem { Path = $"Path: {state.Path}" });
                    InfoItems.Add(new ActionInfoItem { Text = "Copy Path", Command = _copyPathCommand });
                }
            }

            _infoPopupHost.BindItems(InfoItems);
            CommandManager.InvalidateRequerySuggested();
        }

        private bool CanCopyCurrentPath() => !string.IsNullOrWhiteSpace(_currentRawPath);

        private void CopyCurrentPathToClipboard()
        {
            if (!CanCopyCurrentPath())
            {
                return;
            }

            try
            {
                Clipboard.SetText(_currentRawPath);
            }
            catch
            {
                // Clipboard 被其它进程占用时静默失败，避免影响主交互。
            }
        }

        /// <summary>
        /// 命中测试：判断当前鼠标是否位于 tab 自身的按钮区域。
        /// </summary>
        private bool IsPointerOverActionButton()
        {
            DependencyObject? current = Mouse.DirectlyOver as DependencyObject;
            while (current != null && current != this)
            {
                if (current is ButtonBase)
                {
                    return true;
                }

                current = Media.VisualTreeHelper.GetParent(current);
            }

            return false;
        }

        private void OnControlUnloaded(object sender, RoutedEventArgs e)
        {
            _infoPopupHost.Dispose();
        }

        #endregion
    }
}