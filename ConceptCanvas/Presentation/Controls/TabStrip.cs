using ConceptCanvas.Application.Navigation;
using ConceptCanvas.Application.Navigation.Tabs.Controllers;
using ConceptCanvas.Domain.Pages.Contracts;
using ConceptCanvas.Domain.Pages.Models;
using ConceptCanvas.Domain.Tabs.Models;
using ConceptCanvas.Presentation.Commands;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Threading;
using Brushes = System.Windows.Media.Brushes;
using Point = System.Windows.Point;

namespace ConceptCanvas.Presentation.Controls
{
    public class TabStrip : ItemsControl
    {
        private DateTime _suppressToolTipUntil = DateTime.MinValue;
        private TabPanel? _panel;
        private bool _isConfigured;
        private bool _syncingCurrentTextPagePagination;
        private INotifyPropertyChanged? _currentTextPageSettingsNotifier;

        public TabPanel? Panel => _panel;
        public NavigationCoordinator? Navigation { get; private set; }
        public TabManager? Manager { get; private set; }
        public IPageManager? PageManager { get; private set; }

        private readonly RelayCommand<TabItemModel> _closeTabCommand;
        private readonly RelayCommand<TabItemModel> _pinTabCommand;
        public ICommand OpenTabCommand { get; }

        public event EventHandler<TabStripOperationFailedEventArgs>? OperationFailed;

        static TabStrip()
        {
            DefaultStyleKeyProperty.OverrideMetadata(
                typeof(TabStrip),
                new FrameworkPropertyMetadata(typeof(TabStrip)));
        }

        public TabStrip()
        {
            _closeTabCommand = new RelayCommand<TabItemModel>(tab =>
            {
                if (tab == null) return;
                CloseTab(tab);
            });

            _pinTabCommand = new RelayCommand<TabItemModel>(tab =>
            {
                if (tab == null || Manager == null) return;
                if (tab.IsPinned) Manager.UnpinTab(tab);
                else Manager.PinTab(tab);
            });

            OpenTabCommand = new RelayCommand(() =>
            {
                if (!IsConfigured()) return;
                FireAndForget(OpenPageAsync(PageDefinition.OtherPage, "New Tab"), "OpenNewTab");
            });

            var factory = new FrameworkElementFactory(typeof(TabPanel));
            factory.SetValue(TabPanel.BackgroundProperty, Brushes.Transparent);
            factory.SetValue(TabPanel.IsHitTestVisibleProperty, true);
            factory.SetBinding(TabPanel.OwnerProperty, new Binding
            {
                RelativeSource = new RelativeSource(RelativeSourceMode.FindAncestor, typeof(TabStrip), 1)
            });
            ItemsPanel = new ItemsPanelTemplate(factory);
        }

        public void Configure(TabManager manager, IPageManager pageManager, NavigationCoordinator navigation)
        {
            if (_isConfigured)
            {
                throw new InvalidOperationException("TabStrip is already configured.");
            }

            Manager = manager ?? throw new ArgumentNullException(nameof(manager));
            PageManager = pageManager ?? throw new ArgumentNullException(nameof(pageManager));
            Navigation = navigation ?? throw new ArgumentNullException(nameof(navigation));

            ItemsSource = Manager.Tabs;

            var binding = new Binding(nameof(TabManager.SelectedItem))
            {
                Source = Manager,
                Mode = BindingMode.OneWay
            };
            SetBinding(SelectedItemProperty, binding);

            Manager.PropertyChanged += OnManagerPropertyChanged;
            PageManager.PropertyChanged += OnPageManagerPropertyChanged;

            _isConfigured = true;
            ApplyPanelConfig();
            RefreshCurrentTextPagePaginationState();
            InvalidateMeasure();
            InvalidateArrange();
        }

        public TabItemModel? SelectedItem
        {
            get => (TabItemModel?)GetValue(SelectedItemProperty);
            set => SetValue(SelectedItemProperty, value);
        }

        public static readonly DependencyProperty SelectedItemProperty =
            DependencyProperty.Register(
                nameof(SelectedItem),
                typeof(TabItemModel),
                typeof(TabStrip),
                new FrameworkPropertyMetadata(
                    null,
                    FrameworkPropertyMetadataOptions.BindsTwoWayByDefault,
                    OnSelectedItemChanged));

        public bool IsMultiLine
        {
            get => (bool)GetValue(IsMultiLineProperty);
            set => SetValue(IsMultiLineProperty, value);
        }
        public static readonly DependencyProperty IsMultiLineProperty =
            DependencyProperty.Register(
                nameof(IsMultiLine),
                typeof(bool),
                typeof(TabStrip),
                new FrameworkPropertyMetadata(
                    true,
                    FrameworkPropertyMetadataOptions.AffectsMeasure | FrameworkPropertyMetadataOptions.AffectsArrange,
                    OnPanelConfigChanged));

        public int MaxDisplayRowsMultiLine
        {
            get => (int)GetValue(MaxDisplayRowsMultiLineProperty);
            set => SetValue(MaxDisplayRowsMultiLineProperty, value);
        }
        public static readonly DependencyProperty MaxDisplayRowsMultiLineProperty =
            DependencyProperty.Register(
                nameof(MaxDisplayRowsMultiLine),
                typeof(int),
                typeof(TabStrip),
                new FrameworkPropertyMetadata(
                    3,
                    FrameworkPropertyMetadataOptions.AffectsMeasure | FrameworkPropertyMetadataOptions.AffectsArrange,
                    OnPanelConfigChanged));

        public double TabHeight
        {
            get => (double)GetValue(TabHeightProperty);
            set => SetValue(TabHeightProperty, value);
        }
        public static readonly DependencyProperty TabHeightProperty =
            DependencyProperty.Register(
                nameof(TabHeight),
                typeof(double),
                typeof(TabStrip),
                new FrameworkPropertyMetadata(
                    32d,
                    FrameworkPropertyMetadataOptions.AffectsMeasure | FrameworkPropertyMetadataOptions.AffectsArrange,
                    OnPanelConfigChanged));

        public double MinTabWidth
        {
            get => (double)GetValue(MinTabWidthProperty);
            set => SetValue(MinTabWidthProperty, value);
        }
        public static readonly DependencyProperty MinTabWidthProperty =
            DependencyProperty.Register(
                nameof(MinTabWidth),
                typeof(double),
                typeof(TabStrip),
                new FrameworkPropertyMetadata(
                    60d,
                    FrameworkPropertyMetadataOptions.AffectsMeasure | FrameworkPropertyMetadataOptions.AffectsArrange,
                    OnPanelConfigChanged));

        public double MaxTabWidth
        {
            get => (double)GetValue(MaxTabWidthProperty);
            set => SetValue(MaxTabWidthProperty, value);
        }
        public static readonly DependencyProperty MaxTabWidthProperty =
            DependencyProperty.Register(
                nameof(MaxTabWidth),
                typeof(double),
                typeof(TabStrip),
                new FrameworkPropertyMetadata(
                    300d,
                    FrameworkPropertyMetadataOptions.AffectsMeasure | FrameworkPropertyMetadataOptions.AffectsArrange,
                    OnPanelConfigChanged));

        public double TabHorizontalSpacing
        {
            get => (double)GetValue(TabHorizontalSpacingProperty);
            set => SetValue(TabHorizontalSpacingProperty, value);
        }
        public static readonly DependencyProperty TabHorizontalSpacingProperty =
            DependencyProperty.Register(
                nameof(TabHorizontalSpacing),
                typeof(double),
                typeof(TabStrip),
                new FrameworkPropertyMetadata(
                    10d,
                    FrameworkPropertyMetadataOptions.AffectsMeasure | FrameworkPropertyMetadataOptions.AffectsArrange,
                    OnPanelConfigChanged));

        public double TabVerticalSpacing
        {
            get => (double)GetValue(TabVerticalSpacingProperty);
            set => SetValue(TabVerticalSpacingProperty, value);
        }
        public static readonly DependencyProperty TabVerticalSpacingProperty =
            DependencyProperty.Register(
                nameof(TabVerticalSpacing),
                typeof(double),
                typeof(TabStrip),
                new FrameworkPropertyMetadata(
                    0d,
                    FrameworkPropertyMetadataOptions.AffectsMeasure | FrameworkPropertyMetadataOptions.AffectsArrange,
                    OnPanelConfigChanged));

        public bool CurrentTextPagePaginationEnabled
        {
            get => (bool)GetValue(CurrentTextPagePaginationEnabledProperty);
            set => SetValue(CurrentTextPagePaginationEnabledProperty, value);
        }
        public static readonly DependencyProperty CurrentTextPagePaginationEnabledProperty =
            DependencyProperty.Register(
                nameof(CurrentTextPagePaginationEnabled),
                typeof(bool),
                typeof(TabStrip),
                new FrameworkPropertyMetadata(
                    true,
                    FrameworkPropertyMetadataOptions.BindsTwoWayByDefault,
                    OnCurrentTextPagePaginationEnabledChanged));

        public bool CanConfigureCurrentTextPagePagination
        {
            get => (bool)GetValue(CanConfigureCurrentTextPagePaginationProperty);
            private set => SetValue(CanConfigureCurrentTextPagePaginationProperty, value);
        }
        public static readonly DependencyProperty CanConfigureCurrentTextPagePaginationProperty =
            DependencyProperty.Register(
                nameof(CanConfigureCurrentTextPagePagination),
                typeof(bool),
                typeof(TabStrip),
                new FrameworkPropertyMetadata(false));

        protected override DependencyObject GetContainerForItemOverride() => new TabItemView();

        protected override void PrepareContainerForItemOverride(DependencyObject element, object item)
        {
            base.PrepareContainerForItemOverride(element, item);

            if (element is TabItemView view && item is TabItemModel tab)
            {
                view.DataContext = tab;
                view.SetBinding(TabItemView.IsPinnedProperty, new Binding(nameof(TabItemModel.IsPinned)));

                view.CloseTabCommand = _closeTabCommand;
                view.PinTabCommand = _pinTabCommand;
                view.CommandParameter = tab;
                view.Manager = Manager;
                view.OwnerStrip = this;

                view.IsSelected = SelectedItem == tab;
            }
        }

        protected override bool IsItemItsOwnContainerOverride(object item) => item is TabItemView;

        protected override void ClearContainerForItemOverride(DependencyObject element, object item)
        {
            if (element is TabItemView view)
            {
                view.DataContext = null;
            }

            base.ClearContainerForItemOverride(element, item);
        }

        protected override void OnPreviewMouseWheel(MouseWheelEventArgs e)
        {
            NotifyWheelInteraction();

            if ((Keyboard.Modifiers & ModifierKeys.Control) == ModifierKeys.Control &&
                HandleCtrlWheel(e.Delta))
            {
                e.Handled = true;
                return;
            }

            base.OnPreviewMouseWheel(e);
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);

            if (_panel == null || !IsMouseCaptured)
            {
                return;
            }

            _panel.DragTo(e.GetPosition(_panel));
        }

        protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e)
        {
            base.OnMouseLeftButtonUp(e);
            EndDrag();
        }

        protected override void OnMouseLeave(MouseEventArgs e)
        {
            base.OnMouseLeave(e);
            EndDrag();
        }

        public bool HandleCtrlWheel(int delta)
        {
            NotifyWheelInteraction();
            if (Manager == null || Manager.Count == 0) return false;

            int offset = delta > 0 ? -1 : 1;
            SelectByOffset(offset);
            return true;
        }

        internal void NotifyWheelInteraction()
        {
            _suppressToolTipUntil = DateTime.UtcNow.AddMilliseconds(500);
        }

        internal bool ShouldSuppressTabToolTip() => DateTime.UtcNow < _suppressToolTipUntil;

        internal void AttachPanel(TabPanel panel)
        {
            _panel = panel;
            ApplyPanelConfig();
            InvalidateMeasure();
            InvalidateArrange();
        }

        internal void NotifyMouseDown(TabItemModel tab, Point pos)
        {
            if (_panel == null) return;

            Point panelPoint = TranslatePoint(pos, _panel);
            _panel.BeginDrag(tab, panelPoint);
            CaptureMouse();
        }

        internal void SelectTab(TabItemModel tab)
        {
            if (tab == null || Navigation == null) return;

            FireAndForget(Navigation.SelectTabAsync(tab), $"SelectTab:{tab.PageId}");
        }

        internal void CloseTab(TabItemModel tab)
        {
            if (tab == null || Navigation == null) return;

            FireAndForget(Navigation.CloseTabAsync(tab), $"CloseTab:{tab.PageId}");
        }

        public Task OpenPageAsync(PageDefinition definition, string title, PageOpenOptions? options = null)
        {
            if (Navigation == null)
            {
                return Task.FromException(new InvalidOperationException("TabStrip is not configured."));
            }

            return Navigation.OpenPageAsync(definition, title, options);
        }

        public void OpenPage(PageDefinition definition, string title, PageOpenOptions? options = null)
        {
            FireAndForget(OpenPageAsync(definition, title, options), "OpenPage");
        }

        public void OpenTextFile(string filePath)
        {
            if (string.IsNullOrWhiteSpace(filePath)) return;

            var options = new PageOpenOptions
            {
                DisplayName = Path.GetFileName(filePath),
                SourceFilePath = filePath,
                TextPrefix = Path.GetFileNameWithoutExtension(filePath),
                TextExtension = Path.GetExtension(filePath)
            };

            FireAndForget(OpenPageAsync(PageDefinition.Text, Path.GetFileName(filePath), options), "OpenTextFile");
        }

        public async Task SaveCurrentPageAsync()
        {
            if (Manager == null || PageManager == null)
            {
                return;
            }

            var selected = Manager.SelectedItem;
            if (selected == null) return;

            if (PageManager.TryGetController(selected.PageId, out var controller) && controller is IPageSaveSupport savable)
            {
                await savable.SaveAsync();
            }
        }

        public Task SaveAllPagesAsync()
        {
            return Task.CompletedTask;
        }

        private void EndDrag()
        {
            _panel?.EndDrag();

            if (IsMouseCaptured)
            {
                ReleaseMouseCapture();
            }
        }

        private void SelectByOffset(int offset)
        {
            if (Manager == null || Manager.Count == 0) return;

            int current = Manager.SelectedItem == null
                ? 0
                : Manager.IndexOf(Manager.SelectedItem);

            if (current < 0) current = 0;
            int next = current + offset;
            if (next < 0 || next >= Manager.Count)
                return;

            var tab = Manager.GetTabAt(next);
            if (tab != null)
            {
                SelectTab(tab);
            }
        }

        private async void FireAndForget(Task task, string operation)
        {
            try
            {
                await task;
            }
            catch (Exception ex)
            {
                ReportOperationFailed(operation, ex);
            }
        }

        private void ReportOperationFailed(string operation, Exception exception)
        {
            Debug.WriteLine($"[TabStrip] {operation} failed. {exception}");
            OperationFailed?.Invoke(this, new TabStripOperationFailedEventArgs(operation, exception));
        }

        private bool IsConfigured() => _isConfigured && Navigation != null && Manager != null && PageManager != null;

        private static void OnSelectedItemChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
        {
            var strip = (TabStrip)d;

            if (e.OldValue is TabItemModel oldItem &&
                strip.ItemContainerGenerator.ContainerFromItem(oldItem) is TabItemView oldView)
                oldView.IsSelected = false;

            if (e.NewValue is TabItemModel newItem &&
                strip.ItemContainerGenerator.ContainerFromItem(newItem) is TabItemView newView)
                newView.IsSelected = true;

            if (e.NewValue is TabItemModel selected)
            {
                strip.EnsureSelectedTabVisible(selected);
            }
        }

        private static void OnPanelConfigChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
        {
            if (d is TabStrip strip)
            {
                strip.ApplyPanelConfig();
            }
        }

        protected override void OnLostMouseCapture(MouseEventArgs e)
        {
            EndDrag();
            base.OnLostMouseCapture(e);
        }

        private void ApplyPanelConfig()
        {
            if (_panel == null) return;

            _panel.IsMultiLine = IsMultiLine;
            _panel.MaxDisplayRowsMultiLine = Math.Max(1, MaxDisplayRowsMultiLine);
            _panel.TabHeight = Math.Max(1, TabHeight);
            _panel.MinTabWidth = Math.Max(1, MinTabWidth);
            _panel.MaxTabWidth = Math.Max(_panel.MinTabWidth, MaxTabWidth);
            _panel.TabHorizontalSpacing = Math.Max(0, TabHorizontalSpacing);
            _panel.TabVerticalSpacing = Math.Max(0, TabVerticalSpacing);

            _panel.InvalidateMeasure();
            _panel.InvalidateArrange();
            InvalidateMeasure();
            InvalidateArrange();

            if (SelectedItem != null)
            {
                Dispatcher.BeginInvoke(new Action(() =>
                {
                    if (SelectedItem != null)
                    {
                        EnsureSelectedTabVisible(SelectedItem);
                    }
                }), DispatcherPriority.Loaded);
            }
        }

        private void EnsureSelectedTabVisible(TabItemModel selected)
        {
            if (_panel == null) return;

            if (_panel.EnsureTabVisible(selected)) return;

            Dispatcher.BeginInvoke(new Action(() =>
            {
                _panel?.EnsureTabVisible(selected);
            }), DispatcherPriority.Loaded);
        }

        private void OnManagerPropertyChanged(object? sender, PropertyChangedEventArgs e)
        {
            if (string.IsNullOrWhiteSpace(e.PropertyName) ||
                e.PropertyName == nameof(TabManager.SelectedItem))
            {
                RefreshCurrentTextPagePaginationState();
            }
        }

        private void OnPageManagerPropertyChanged(object? sender, PropertyChangedEventArgs e)
        {
            if (string.IsNullOrWhiteSpace(e.PropertyName) ||
                e.PropertyName == nameof(IPageManager.CurrentPage))
            {
                RefreshCurrentTextPagePaginationState();
            }
        }

        private void OnCurrentTextPageSettingsPropertyChanged(object? sender, PropertyChangedEventArgs e)
        {
            if (string.IsNullOrWhiteSpace(e.PropertyName) ||
                e.PropertyName == nameof(ITextPagePaginationSettings.IsPaginationEnabled))
            {
                RefreshCurrentTextPagePaginationState();
            }
        }

        private void RefreshCurrentTextPagePaginationState()
        {
            var nextSettings = TryGetCurrentTextPagePaginationSettings();
            var nextNotifier = nextSettings as INotifyPropertyChanged;
            if (!ReferenceEquals(_currentTextPageSettingsNotifier, nextNotifier))
            {
                if (_currentTextPageSettingsNotifier != null)
                {
                    _currentTextPageSettingsNotifier.PropertyChanged -= OnCurrentTextPageSettingsPropertyChanged;
                }

                _currentTextPageSettingsNotifier = nextNotifier;
                if (_currentTextPageSettingsNotifier != null)
                {
                    _currentTextPageSettingsNotifier.PropertyChanged += OnCurrentTextPageSettingsPropertyChanged;
                }
            }

            CanConfigureCurrentTextPagePagination = nextSettings != null;

            _syncingCurrentTextPagePagination = true;
            try
            {
                CurrentTextPagePaginationEnabled = nextSettings?.IsPaginationEnabled ?? true;
            }
            finally
            {
                _syncingCurrentTextPagePagination = false;
            }
        }

        private ITextPagePaginationSettings? TryGetCurrentTextPagePaginationSettings()
        {
            var selected = Manager?.SelectedItem;
            if (selected == null || PageManager == null)
            {
                return null;
            }

            if (!PageManager.TryGetController(selected.PageId, out var controller))
            {
                return null;
            }

            return controller as ITextPagePaginationSettings;
        }

        private static void OnCurrentTextPagePaginationEnabledChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
        {
            if (d is not TabStrip strip || strip._syncingCurrentTextPagePagination)
            {
                return;
            }

            var settings = strip.TryGetCurrentTextPagePaginationSettings();
            if (settings == null)
            {
                return;
            }

            settings.IsPaginationEnabled = (bool)e.NewValue;
            strip.RefreshCurrentTextPagePaginationState();
        }
    }

    public sealed class TabStripOperationFailedEventArgs : EventArgs
    {
        public string Operation { get; }
        public Exception Exception { get; }

        public TabStripOperationFailedEventArgs(string operation, Exception exception)
        {
            Operation = operation;
            Exception = exception;
        }
    }
}
