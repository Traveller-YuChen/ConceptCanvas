using ConceptCanvas.Shell;
using System.Windows;
using System.Windows.Interop;
using Point = System.Windows.Point;

namespace ConceptCanvas.ResourceManagement;

public partial class ResourceWindow : Window
{
    public ResourceWindow()
    {
        InitializeComponent();
    }

    // Prefer space beside the owner and leave the canvas center visible on narrower screens.
    internal void PlaceBesideOwner()
    {
        var screen = System.Windows.Forms.Screen.FromHandle(new System.Windows.Interop.WindowInteropHelper(Owner).Handle);
        var area = screen.WorkingArea;
        var dpi = System.Windows.Media.VisualTreeHelper.GetDpi(Owner);
        var origin = Owner.PointToScreen(new System.Windows.Point());
        double left = area.Left / dpi.DpiScaleX, right = area.Right / dpi.DpiScaleX;
        double top = area.Top / dpi.DpiScaleY, bottom = area.Bottom / dpi.DpiScaleY;
        Height = Math.Max(MinHeight, Math.Min(Height, bottom - top - 16));
        double x = origin.X / dpi.DpiScaleX + Owner.ActualWidth + 8;
        Left = Math.Max(left, Math.Min(x, right - Width - 8));
        Top = Math.Max(top, Math.Min(origin.Y / dpi.DpiScaleY + 44, bottom - Height - 8));
    }

    internal event Action<ResourceWindow, Point>? DockRequested;
    private Point? _moveOrigin;

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);
        ((HwndSource)PresentationSource.FromVisual(this)).AddHook(TrackMove);
    }

    // Keep native title-bar movement, snapping and resizing. Only a move can dock.
    private IntPtr TrackMove(IntPtr hwnd, int message, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        const int Moving = 0x0216, ExitSizeMove = 0x0232;
        if ((message != Moving && message != ExitSizeMove) || Owner is not MainWindow main) return IntPtr.Zero;
        var cursor = System.Windows.Forms.Cursor.Position;
        var screen = new Point(cursor.X, cursor.Y);
        if (message == Moving)
        {
            _moveOrigin ??= new Point(Left, Top);
            main.ShowDockHint(screen);
        }
        else if (_moveOrigin is { } start)
        {
            _moveOrigin = null;
            bool dock = main.ShowDockHint(screen) && (new Point(Left, Top) - start).Length > 2;
            main.ShowDockHint(null);
            if (dock) Dispatcher.InvokeAsync(() => DockRequested?.Invoke(this, screen));
        }
        return IntPtr.Zero;
    }

    internal void PlaceAtPointer(Point screen)
    {
        WindowState = WindowState.Normal;
        var area = System.Windows.Forms.Screen.FromPoint(new System.Drawing.Point((int)screen.X, (int)screen.Y)).WorkingArea;
        var dpi = System.Windows.Media.VisualTreeHelper.GetDpi(this);
        Left = Math.Clamp(screen.X / dpi.DpiScaleX - 80, area.Left / dpi.DpiScaleX,
            Math.Max(area.Left / dpi.DpiScaleX, area.Right / dpi.DpiScaleX - Width));
        Top = Math.Clamp(screen.Y / dpi.DpiScaleY - 18, area.Top / dpi.DpiScaleY,
            Math.Max(area.Top / dpi.DpiScaleY, area.Bottom / dpi.DpiScaleY - Height));
    }

    private void CloseTool(object sender, RoutedEventArgs e) => Close();
}
