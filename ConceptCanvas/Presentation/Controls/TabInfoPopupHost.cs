using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Threading;

namespace ConceptCanvas.Presentation.Controls
{
    /// <summary>
    /// 承载 Tab 信息面板（Popup）的控制器。
    /// 外部通过 RequestOpen/RequestClose 驱动状态，不直接操作 Popup 细节。
    /// </summary>
    internal sealed class TabInfoPopupHost : IDisposable
    {
        private readonly FrameworkElement _owner;
        private readonly DispatcherTimer _openTimer;
        private readonly DispatcherTimer _closeTimer;

        private Popup? _popup;
        private Border? _panelRoot;
        private ItemsControl? _itemsControl;

        internal TabInfoPopupHost(FrameworkElement owner, int openDelayMilliseconds, int closeDelayMilliseconds)
        {
            _owner = owner;

            _openTimer = new DispatcherTimer
            {
                Interval = TimeSpan.FromMilliseconds(openDelayMilliseconds)
            };
            _openTimer.Tick += OnOpenTimerTick;

            _closeTimer = new DispatcherTimer
            {
                Interval = TimeSpan.FromMilliseconds(closeDelayMilliseconds)
            };
            _closeTimer.Tick += OnCloseTimerTick;
        }

        internal bool IsOpen => _popup?.IsOpen ?? false;

        /// <summary>
        /// 只负责创建视图结构，不做绑定。
        /// </summary>
        internal void EnsureCreated()
        {
            if (_popup != null)
            {
                _popup.PlacementTarget = _owner;
                return;
            }

            _itemsControl = new ItemsControl();

            _panelRoot = new Border
            {
                Child = _itemsControl,
                SnapsToDevicePixels = true
            };
            _panelRoot.SetResourceReference(FrameworkElement.StyleProperty, "TabInfoPanelBorderStyle");
            _panelRoot.MouseEnter += OnPanelMouseEnter;
            _panelRoot.MouseMove += OnPanelMouseMove;
            _panelRoot.MouseLeave += OnPanelMouseLeave;

            _popup = new Popup
            {
                PlacementTarget = _owner,
                Placement = PlacementMode.Bottom,
                HorizontalOffset = 0,
                VerticalOffset = 2,
                StaysOpen = true,
                AllowsTransparency = true,
                PopupAnimation = PopupAnimation.Fade,
                Child = _panelRoot
            };
        }

        /// <summary>
        /// 绑定面板项数据。ItemsControl 使用隐式 DataTemplate 自动匹配项类型。
        /// </summary>
        internal void BindItems(IEnumerable<TabInfoItem> items)
        {
            EnsureCreated();

            if (_itemsControl != null)
            {
                _itemsControl.ItemsSource = items;
            }
        }

        internal void RequestOpen()
        {
            EnsureCreated();
            CancelClose();

            if (IsOpen)
            {
                return;
            }

            _openTimer.Stop();
            _openTimer.Start();
        }

        internal void RequestClose()
        {
            CancelOpen();

            if (!IsOpen)
            {
                return;
            }

            _closeTimer.Stop();
            _closeTimer.Start();
        }

        private void OnOpenTimerTick(object? sender, EventArgs e)
        {
            _openTimer.Stop();
            if (_popup != null && !_popup.IsOpen)
            {
                _popup.IsOpen = true;
            }
        }

        private void OnCloseTimerTick(object? sender, EventArgs e)
        {
            _closeTimer.Stop();

            if (CanKeepOpen())
            {
                _closeTimer.Start();
                return;
            }

            if (_popup != null)
            {
                _popup.IsOpen = false;
            }
        }

        private bool CanKeepOpen()
        {
            if (_owner.IsMouseOver)
            {
                return true;
            }

            return _panelRoot?.IsMouseOver ?? false;
        }

        private void CancelOpen()
        {
            _openTimer.Stop();
        }

        private void CancelClose()
        {
            _closeTimer.Stop();
        }

        // 面板内活动：保持打开；移出面板：请求关闭。
        private void OnPanelMouseEnter(object sender, MouseEventArgs e) => CancelClose();
        private void OnPanelMouseMove(object sender, MouseEventArgs e) => CancelClose();
        private void OnPanelMouseLeave(object sender, MouseEventArgs e) => RequestClose();

        public void Dispose()
        {
            CancelOpen();
            CancelClose();
            _openTimer.Tick -= OnOpenTimerTick;
            _closeTimer.Tick -= OnCloseTimerTick;

            if (_panelRoot != null)
            {
                _panelRoot.MouseEnter -= OnPanelMouseEnter;
                _panelRoot.MouseMove -= OnPanelMouseMove;
                _panelRoot.MouseLeave -= OnPanelMouseLeave;
            }

            if (_popup != null)
            {
                _popup.IsOpen = false;
                _popup.Child = null;
                _popup = null;
            }

            _panelRoot = null;
            _itemsControl = null;
        }
    }
}
