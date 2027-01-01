using ConceptCanvas.Tabs;
using ConceptCanvas.Dialogs;
using ConceptCanvas.TextEditor;
using System.ComponentModel;
using System.Windows;
using System.Windows.Input;
using System.Windows.Interop;
using Point = System.Windows.Point;

namespace ConceptCanvas.Shell;

public partial class TextPageWindow : Window
{
    private readonly MainWindow _main;
    private bool _confirmed;
    private bool _moving;
    internal TabItemModel Tab { get; }
    internal TextPageView Page { get; }
    internal TextPageController Controller => (TextPageController)Page.DataContext;
    internal int Index { get; }

    internal TextPageWindow(MainWindow main, TabItemModel tab, TextPageView page, int index)
    {
        _main = main;
        Tab = tab;
        Page = page;
        Index = index;
        InitializeComponent();
        DataContext = Controller;
    }

    internal void OpenAt(Point screen, bool follow)
    {
        var dpi = System.Windows.Media.VisualTreeHelper.GetDpi(_main);
        Left = screen.X / dpi.DpiScaleX - 80;
        Top = screen.Y / dpi.DpiScaleY - 18;
        Show();
        FocusContent();
        // Continue the original press using the native move loop, just like a title drag.
        if (follow && Mouse.LeftButton == MouseButtonState.Pressed)
        {
            DragMove();
            // Esc ends the native move loop before the original button is released.
            if (LeftPressed) Dispatcher.InvokeAsync(Dock);
        }
    }

    private static bool LeftPressed =>
        System.Windows.Forms.Control.MouseButtons.HasFlag(System.Windows.Forms.MouseButtons.Left);

    internal void FocusContent()
    {
        if (Page.Editor.IsVisible) Page.Editor.Focus();
        else Page.Reader.Focus();
    }

    internal void FocusPage()
    {
        if (WindowState == WindowState.Minimized) WindowState = WindowState.Normal;
        Activate();
        FocusContent();
    }

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);
        ((HwndSource)PresentationSource.FromVisual(this)).AddHook(TrackMove);
    }

    private IntPtr TrackMove(IntPtr hwnd, int message, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        const int Moving = 0x0216, ExitSizeMove = 0x0232;
        if (message == Moving || (message == ExitSizeMove && _moving))
        {
            var cursor = System.Windows.Forms.Cursor.Position;
            _moving = message == Moving;
            bool dock = _main.PreviewTextDock(new Point(cursor.X, cursor.Y));
            if (!_moving)
            {
                _main.PreviewTextDock(null);
                if (dock && !LeftPressed)
                    Dispatcher.InvokeAsync(Dock);
            }
        }
        return IntPtr.Zero;
    }

    private async void Dock()
    {
        try { await _main.DockTextAsync(this); }
        catch (Exception ex) { MessageBox.Show(this, ex.Message, "停靠失败"); }
    }

    private void Save()
    {
        try { DocumentConflictWindow.TrySave(this, Controller); }
        catch (Exception ex) { MessageBox.Show(this, ex.Message, "保存失败"); }
    }

    protected override void OnPreviewKeyDown(KeyEventArgs e)
    {
        base.OnPreviewKeyDown(e);
        if (Keyboard.Modifiers != ModifierKeys.Control) return;
        if (e.Key == Key.S) { e.Handled = true; Save(); }
        if (e.Key == Key.W) { e.Handled = true; Close(); }
    }

    protected override void OnPreviewMouseWheel(MouseWheelEventArgs e)
    {
        base.OnPreviewMouseWheel(e);
        if (Keyboard.Modifiers != ModifierKeys.Control) return;
        TextDisplaySettings.Current.FontSize += Math.Sign(e.Delta);
        e.Handled = true;
    }

    internal void CloseAfterConfirmation()
    {
        _confirmed = true;
        Close();
    }

    protected override void OnClosing(CancelEventArgs e)
    {
        base.OnClosing(e);
        if (!e.Cancel && !_confirmed) e.Cancel = !_main.ConfirmPageClose(Tab, this);
    }

    protected override void OnClosed(EventArgs e)
    {
        if (_moving) _main.PreviewTextDock(null);
        _main.TextWindowClosed(this);
        base.OnClosed(e);
    }

    private void SavePage(object sender, RoutedEventArgs e) => Save();
    private void DockPage(object sender, RoutedEventArgs e) => Dock();
    private void MinimizePage(object sender, RoutedEventArgs e) => WindowState = WindowState.Minimized;
    private void ToggleSize(object sender, RoutedEventArgs e) =>
        WindowState = WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized;
    private void ClosePage(object sender, RoutedEventArgs e) => Close();
}
