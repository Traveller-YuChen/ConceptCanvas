using ConceptCanvas.Tabs;
using ConceptCanvas.TextEditor;
using ConceptCanvas.Workspace;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Media3D;
using Screen = System.Windows.Forms.Screen;

namespace ConceptCanvas.Shell
{
    public partial class MainWindow
    {
        private const int WM_GETMINMAXINFO = 0x0024;

        [StructLayout(LayoutKind.Sequential)]
        private struct POINT { public int x; public int y; }

        [StructLayout(LayoutKind.Sequential)]
        private struct MINMAXINFO
        {
            public POINT ptReserved;
            public POINT ptMaxSize;
            public POINT ptMaxPosition;
            public POINT ptMinTrackSize;
            public POINT ptMaxTrackSize;
        }

        private void MainWindow_Loaded(object sender, RoutedEventArgs e)
        {
            var hwnd = new WindowInteropHelper(this).Handle;
            var hwndSource = HwndSource.FromHwnd(hwnd);
            hwndSource?.AddHook(WndProc);

            var screen = Screen.FromHandle(hwnd);
            var wa = screen.WorkingArea;
            var dpi = VisualTreeHelper.GetDpi(this);

            double waLeft = wa.Left / dpi.DpiScaleX;
            double waTop = wa.Top / dpi.DpiScaleY;
            double waWidth = wa.Width / dpi.DpiScaleX;
            double waHeight = wa.Height / dpi.DpiScaleY;

            MinWidth = Math.Min(960, waWidth);
            MinHeight = Math.Min(600, waHeight);
            Width = waWidth * 0.75;
            Height = waHeight * 0.75;
            Left = waLeft + (waWidth - Width) / 2;
            Top = waTop + (waHeight - Height) / 2;
        }

        private IntPtr WndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
        {
            if (msg == WM_GETMINMAXINFO)
            {
                WmGetMinMaxInfo(hwnd, lParam);
                handled = true;
            }

            return IntPtr.Zero;
        }

        private void WmGetMinMaxInfo(IntPtr hwnd, IntPtr lParam)
        {
            MINMAXINFO mmi = Marshal.PtrToStructure<MINMAXINFO>(lParam);

            var screen = Screen.FromHandle(hwnd);
            var wa = screen.WorkingArea;

            mmi.ptMaxPosition.x = wa.Left;
            mmi.ptMaxPosition.y = wa.Top;
            mmi.ptMaxSize.x = wa.Width;
            mmi.ptMaxSize.y = wa.Height;

            mmi.ptMaxTrackSize.x = mmi.ptMaxSize.x;
            mmi.ptMaxTrackSize.y = mmi.ptMaxSize.y;

            var dpi = VisualTreeHelper.GetDpi(this);
            mmi.ptMinTrackSize.x = Math.Min(wa.Width, (int)Math.Ceiling(MinWidth * dpi.DpiScaleX));
            mmi.ptMinTrackSize.y = Math.Min(wa.Height, (int)Math.Ceiling(MinHeight * dpi.DpiScaleY));

            Marshal.StructureToPtr(mmi, lParam, true);
        }

        protected override void OnPreviewMouseWheel(MouseWheelEventArgs e)
        {
            if ((Keyboard.Modifiers & ModifierKeys.Control) == ModifierKeys.Control &&
                TryHandleCtrlWheel(e))
            {
                e.Handled = true;
                return;
            }

            base.OnPreviewMouseWheel(e);
        }

        private bool TryHandleCtrlWheel(MouseWheelEventArgs e)
        {
            var source = e.OriginalSource as DependencyObject;
            if (source == null)
            {
                return false;
            }

            if (MainTabStrip != null && IsDescendantOf(source, MainTabStrip))
            {
                return MainTabStrip.HandleCtrlWheel(e.Delta);
            }

            if (CurrentPageHost != null && IsDescendantOf(source, CurrentPageHost))
            {
                if (CurrentPageHost.Content is ResourceManagement.ResourcePageView) return false;
                var selected = _viewModel.TabManager.SelectedItem;
                if (selected?.Definition.Type == PageType.text &&
                    CurrentPageHost.Content is TextPageView)
                {
                    TextDisplaySettings.Current.FontSize += Math.Sign(e.Delta);
                    return true;
                }

                if (CurrentPageHost.Content is CanvasEditor.CanvasPageView canvas)
                    canvas.HandleImageWheel(source, e.Delta);
                return true;
            }

            return false;
        }

        private static bool IsDescendantOf(DependencyObject? child, DependencyObject ancestor)
        {
            var current = child;
            while (current != null)
            {
                if (ReferenceEquals(current, ancestor))
                {
                    return true;
                }

                current = GetParent(current);
            }

            return false;
        }

        private static DependencyObject? GetParent(DependencyObject current)
        {
            if (current is Visual || current is Visual3D)
            {
                return VisualTreeHelper.GetParent(current);
            }

            if (current is FrameworkContentElement frameworkContentElement)
            {
                return frameworkContentElement.Parent;
            }

            if (current is ContentElement contentElement)
            {
                return ContentOperations.GetParent(contentElement);
            }

            return null;
        }
    }
}
