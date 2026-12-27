using ConceptCanvas.CanvasEditor;
using ConceptCanvas.TextEditor;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;

namespace ConceptCanvas.Shell;

public partial class MainWindow
{
    private void DisplayMenu_Click(object sender, RoutedEventArgs e)
    {
        var menu = BuildDisplayMenu();
        menu.PlacementTarget = (Button)sender;
        menu.Placement = PlacementMode.Bottom;
        menu.IsOpen = true;
    }

    private ContextMenu BuildDisplayMenu()
    {
        var options = TextDisplaySettings.Current;
        var menu = new ContextMenu
        {
            Style = (Style)FindResource("TopBarMenuContextMenuStyle")
        };
        var itemStyle = (Style)FindResource("TopBarMenuItemStyle");
        if (CurrentPageHost.Content is CanvasPageView canvas)
        {
            var fit = CreateMenuItem("显示全部元素", "", itemStyle);
            fit.IsEnabled = canvas.World.Children.Count > 0;
            fit.Click += (_, _) => canvas.FitElements();
            var zoomIn = CreateMenuItem("放大画布", "滚轮向上", itemStyle);
            var zoomOut = CreateMenuItem("缩小画布", "滚轮向下", itemStyle);
            zoomIn.StaysOpenOnClick = zoomOut.StaysOpenOnClick = true;
            zoomIn.Click += (_, _) => canvas.ZoomStep(1);
            zoomOut.Click += (_, _) => canvas.ZoomStep(-1);
            var actual = CreateMenuItem("恢复到 100%", "", itemStyle);
            actual.Click += (_, _) => canvas.ActualSize();
            var details = CreateMenuItem("显示节点正文栏", "", itemStyle);
            details.IsCheckable = true;
            details.IsChecked = canvas.DetailsVisible;
            details.Click += (_, _) => canvas.TogglePanel();
            menu.Items.Add(fit);
            menu.Items.Add(zoomIn);
            menu.Items.Add(zoomOut);
            menu.Items.Add(actual);
            menu.Items.Add(details);
            return menu;
        }
        var larger = new MenuItem { Header = "增大字号", InputGestureText = "Ctrl + 滚轮向上", StaysOpenOnClick = true };
        var smaller = new MenuItem { Header = "减小字号", InputGestureText = "Ctrl + 滚轮向下", StaysOpenOnClick = true };
        var reset = new MenuItem { Header = "恢复默认字号（16）", StaysOpenOnClick = true };
        var sizes = new MenuItem();
        var numbers = new MenuItem { Header = "显示行号", IsCheckable = true, IsChecked = options.ShowNumbers };
        var layout = new MenuItem { Header = "文本布局…" };

        void Refresh()
        {
            sizes.Header = $"字号    {options.FontSize}";
            larger.IsEnabled = options.FontSize < TextDisplaySettings.MaxSize;
            smaller.IsEnabled = options.FontSize > TextDisplaySettings.MinSize;
            reset.IsEnabled = options.FontSize != TextDisplaySettings.DefaultSize;
            foreach (MenuItem item in sizes.Items) item.IsChecked = (int)item.Header == options.FontSize;
        }

        foreach (int value in new[] { 10, 12, 14, 16, 18, 20, 22, 24, 28, 32, 36, 40 })
        {
            var item = new MenuItem { Header = value, IsCheckable = true, Style = itemStyle };
            item.Click += (_, _) => options.FontSize = value;
            sizes.Items.Add(item);
        }
        larger.Click += (_, _) => { options.FontSize++; Refresh(); };
        smaller.Click += (_, _) => { options.FontSize--; Refresh(); };
        reset.Click += (_, _) => { options.FontSize = TextDisplaySettings.DefaultSize; Refresh(); };
        numbers.Click += (_, _) => options.ShowNumbers = numbers.IsChecked;
        layout.Click += (_, _) =>
        {
            OpenSettingsButton_Click(this, new RoutedEventArgs());
            _settingsWindow?.ShowTextLayout();
        };
        Refresh();
        foreach (var item in new[] { sizes, larger, smaller, reset, numbers, layout })
            item.Style = itemStyle;
        menu.Items.Add(sizes);
        menu.Items.Add(larger);
        menu.Items.Add(smaller);
        menu.Items.Add(reset);
        menu.Items.Add(new Separator
        {
            Background = (System.Windows.Media.Brush)FindResource("Brush.TabStripBorder"),
            Margin = new Thickness(8, 4, 8, 4)
        });
        menu.Items.Add(numbers);
        menu.Items.Add(layout);
        return menu;
    }
}
