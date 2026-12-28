using ConceptCanvas.Dialogs;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using Point = System.Windows.Point;
using Image = System.Windows.Controls.Image;

namespace ConceptCanvas.ResourceManagement;

public partial class ResourcePageView
{
    private readonly Dictionary<int, Button> _visible = [];
    private readonly ResourceSelection _selection = new();
    private HashSet<string> _selected => _selection.Keys;
    private int _columns = 1;
    private double _cellWidth = 120, _cellHeight = 120;
    private Point _origin;
    private readonly Border _box = new() { BorderThickness = new Thickness(1), IsHitTestVisible = false, Opacity = .55 };

    private void InitCards()
    {
        Scale.ValueChanged += (_, _) => LayoutCards();
        Scroll.SizeChanged += (_, _) => LayoutCards();
        Scroll.PreviewMouseWheel += (_, e) =>
        {
            if (Keyboard.Modifiers != ModifierKeys.Control || _list) return;
            Scale.Value = Math.Clamp(Scale.Value + 10 * Math.Sign(e.Delta), Scale.Minimum, Scale.Maximum);
            e.Handled = true;
        };
        _box.SetResourceReference(BorderBrushProperty, "Brush.TabHighlight");
        _box.SetResourceReference(BackgroundProperty, "Brush.ButtonHoverBackground");
        Panel.SetZIndex(_box, 2);
        Cards.MouseLeftButtonDown += (_, e) =>
        {
            if (e.OriginalSource != Cards) return;
            Cards.Focus();
            _origin = e.GetPosition(Cards);
            _selection.Reset();
            PaintSelection();
            Cards.CaptureMouse();
        };
        Cards.MouseMove += (_, e) =>
        {
            if (!Cards.IsMouseCaptured || e.LeftButton != MouseButtonState.Pressed) return;
            var rect = new Rect(_origin, e.GetPosition(Cards));
            if (!Cards.Children.Contains(_box)) Cards.Children.Add(_box);
            Canvas.SetLeft(_box, rect.X);
            Canvas.SetTop(_box, rect.Y);
            _box.Width = rect.Width;
            _box.Height = rect.Height;
            _selected.Clear();
            for (int i = 0; i < Entries.Count; i++)
                if (rect.IntersectsWith(Bounds(i))) _selected.Add(Entries[i].Key);
            PaintSelection();
        };
        Cards.MouseLeftButtonUp += (_, _) => Cards.ReleaseMouseCapture();
        Cards.LostMouseCapture += (_, _) => Cards.Children.Remove(_box);
    }

    private void Display(double offset = 0, bool keep = false)
    {
        if (!_nodes.ContainsKey(Location)) return;
        Entries = Results();
        RenderFilters();
        _selection.Reset(keep ? Entries : null);
        Empty.Text = Entries.Count != 0 ? "" : _filters.Count != 0 || Search.Text.Trim().Length != 0 ? "没有匹配的资源" :
            Location == Quick ? "右键目录可固定到快捷访问。" : Location == Recent ? "预览或插入图片后会显示在这里。" :
            InProject ? "暂无引用。右键全局图片可添加到项目。" : "暂无图片，点击「导入」添加。";
        UpdateAddress();
        ClearCards();
        LayoutCards();
        Scroll.ScrollToVerticalOffset(offset);
        PaintSelection();
    }

    private void ClearCards()
    {
        _visible.Clear();
        Cards.Children.Clear();
    }

    private Rect Bounds(int i) => new(i % _columns * _cellWidth + 3, i / _columns * _cellHeight + 3,
        Math.Max(1, _cellWidth - 6), _cellHeight - 6);

    private void LayoutCards()
    {
        if (_building || Scroll.ActualWidth <= 0) return;
        double width = Math.Max(1, Scroll.ActualWidth - SystemParameters.VerticalScrollBarWidth - 2);
        int columns = _list ? 1 : Math.Max(1, (int)(width / Scale.Value));
        double height = _list ? 46 : Math.Min(width, Scale.Value) * .76 + 42;
        if (_columns != columns || _cellWidth != width / columns || height != _cellHeight) ClearCards();
        _columns = columns;
        _cellWidth = width / columns;
        _cellHeight = height;
        Cards.Height = Math.Max(Scroll.ActualHeight, Math.Ceiling((double)Entries.Count / columns) * height);
        Realize();
    }

    private void Scrolled(object sender, ScrollChangedEventArgs e) => Realize();

    // Realize only the viewport and one buffer row on each side.
    private void Realize()
    {
        if (_shell == null || Scroll.ActualWidth <= 0) return;
        int start = Math.Max(0, (int)(Scroll.VerticalOffset / _cellHeight) - 1) * _columns;
        int end = Math.Min(Entries.Count, ((int)((Scroll.VerticalOffset + Scroll.ActualHeight) / _cellHeight) + 2) * _columns);
        foreach (int i in _visible.Keys.Where(i => i < start || i >= end).ToArray())
        {
            Cards.Children.Remove(_visible[i]);
            _visible.Remove(i);
        }
        for (int i = start; i < end; i++)
            if (!_visible.ContainsKey(i)) CreateCard(i);
    }

    private void CreateCard(int index)
    {
        var entry = Entries[index];
        var rect = Bounds(index);
        double size = Math.Max(1, Math.Min(rect.Width - 12, rect.Height - (_list ? 10 : 30)));
        var panel = new StackPanel { Orientation = _list ? Orientation.Horizontal : Orientation.Vertical };
        var preview = new Image { Height = size, Width = size };
        if (entry.Image != null) panel.Children.Add(preview);
        else
        {
            var folder = new System.Windows.Shapes.Path
            {
                Data = Geometry.Parse("M1,4 V2 Q1,1 2,1 H7 L10,4 H19 Q20,4 20,5 V15 Q20,16 19,16 H2 Q1,16 1,15 Z M1,6 H20"),
                Width = size * .78, Height = size * .64, Margin = new Thickness(size * .11, size * .18, size * .11, size * .18),
                StrokeThickness = 1.6, StrokeLineJoin = PenLineJoin.Round, Stretch = Stretch.Uniform
            };
            folder.SetResourceReference(System.Windows.Shapes.Shape.StrokeProperty, "Brush.TabHighlight");
            folder.SetResourceReference(System.Windows.Shapes.Shape.FillProperty, "Brush.ButtonHoverBackground");
            panel.Children.Add(folder);
        }
        panel.Children.Add(new TextBlock { Text = entry.DisplayName, TextTrimming = TextTrimming.CharacterEllipsis,
            TextAlignment = _list ? TextAlignment.Left : TextAlignment.Center, VerticalAlignment = VerticalAlignment.Center,
            Margin = _list ? new Thickness(10,0,0,0) : new Thickness(0,5,0,0),
            Width = Math.Max(1, rect.Width - (_list ? size + 24 : 12)) });
        var card = new Button { Content = panel, Width = rect.Width, Height = rect.Height, Padding = new Thickness(0),
            Tag = entry.Image, Style = (Style)FindResource("PanelAction"), ToolTip = entry.Image is { } info ?
                $"{entry.Label} · {info.Width} × {info.Height}\n{entry.Path}" : entry.Path };
        System.Windows.Automation.AutomationProperties.SetName(card, entry.Label);
        Canvas.SetLeft(card, rect.X);
        Canvas.SetTop(card, rect.Y);
        _visible[index] = card;
        Cards.Children.Add(card);
        Highlight(index, card);
        card.PreviewMouseLeftButtonDown += (_, e) =>
        {
            if (e.ClickCount == 2)
            {
                e.Handled = true;
                if (entry.Image == null) Navigate(entry.Path);
                else PreviewImage(entry);
            }
            else SelectEntry(index, Keyboard.Modifiers);
        };
        card.PreviewMouseRightButtonDown += (_, _) =>
        {
            if (!_selected.Contains(entry.Key)) SelectEntry(index, ModifierKeys.None);
        };
        if (entry.Image is { } image)
        {
            AttachProjectMenu(card, image);
            _ = PreviewAsync(index, card, preview, image);
        }
        else
        {
            var open = PanelMenu.Item("打开");
            open.Click += (_, _) => Navigate(entry.Path);
            card.ContextMenu = PanelMenu.Create();
            card.ContextMenu.Items.Add(open);
            AttachDestination(card, () => entry.Path);
        }
        EnableDrag(card, entry);
        var menu = card.ContextMenu!;
        int baseCount = menu.Items.Count;
        menu.Opened += (_, _) =>
        {
            while (menu.Items.Count > baseCount)
                menu.Items.RemoveAt(menu.Items.Count - 1);
            var selection = _selected.Contains(entry.Key) ? SelectedEntries() : [entry];
            AddCommands(menu, entry.Image == null ? entry.Path : Location, selection);
        };
    }

    private async Task PreviewAsync(int index, Button card, Image preview, ImageResource image)
    {
        try
        {
            await Dispatcher.InvokeAsync(() => { }, System.Windows.Threading.DispatcherPriority.Background);
            if (_visible.GetValueOrDefault(index) != card) return;
            preview.Source = await ResourceManager.Shared.Cache.GetAsync(image.Id, 256);
        }
        catch (Exception ex) { card.ToolTip = "图片不可用 · " + ex.Message; }
    }

    internal void SelectEntry(int index, ModifierKeys keys)
    {
        _selection.Select(Entries, index, keys);
        PaintSelection();
    }

    private void Highlight(int index, Button button)
    {
        bool picked = _selected.Contains(Entries[index].Key);
        button.SetResourceReference(BorderBrushProperty, picked ? "Brush.TabHighlight" : "Brush.WorkspaceBackground");
        if (picked) button.SetResourceReference(BackgroundProperty, "Brush.ButtonHoverBackground");
        else button.ClearValue(BackgroundProperty);
    }

    private void PaintSelection()
    {
        foreach (var pair in _visible) Highlight(pair.Key, pair.Value);
        UpdateDetails();
        Count.Text = $"{Entries.Count} 项" + (_selected.Count == 0 ? "" : $"   已选 {_selected.Count} 项");
    }

    private void SwitchView(object sender, RoutedEventArgs e)
    {
        _list = !_list;
        FitBrowser();
        ClearCards();
        LayoutCards();
    }

    private void SortMenu(object sender, RoutedEventArgs e)
    {
        var menu = PanelMenu.Create((Button)sender);
        foreach (string label in new[] { "最近导入", "名称升序", "名称降序" })
        {
            int index = menu.Items.Count;
            var item = PanelMenu.Item(label, check: _order == index);
            item.Click += (_, _) => { _order = index; Display(keep: true); };
            menu.Items.Add(item);
        }
        menu.IsOpen = true;
    }

    private void BrowseKey(object sender, KeyEventArgs e)
    {
        var key = e.Key == Key.System ? e.SystemKey : e.Key;
        if (Keyboard.Modifiers == ModifierKeys.Alt)
        {
            if (key == Key.Left) Travel(false);
            else if (key == Key.Right) Travel(true);
            else if (key == Key.Up) Navigate(ParentPath(Location));
            else if (key == Key.D) EditAddress();
            else return;
        }
        else if (key == Key.F5) RefreshPage(this, e);
        else if (Keyboard.Modifiers == ModifierKeys.Control && key == Key.F) { Search.Focus(); Search.SelectAll(); }
        else if (e.OriginalSource is TextBox) return;
        else if (HandleFileKey(key)) { }
        else if (key == Key.Escape && Cards.IsMouseCaptured)
        {
            Cards.ReleaseMouseCapture();
            _selected.Clear();
            PaintSelection();
        }
        else if (Keyboard.Modifiers == ModifierKeys.Control && key == Key.A)
        {
            _selected.UnionWith(Entries.Select(i => i.Key));
            PaintSelection();
        }
        else if (key == Key.Enter && _selection.Anchor >= 0 && _selection.Anchor < Entries.Count)
        {
            var entry = Entries[_selection.Anchor];
            if (entry.Image == null) Navigate(entry.Path); else PreviewImage(entry);
        }
        else return;
        e.Handled = true;
    }
}
