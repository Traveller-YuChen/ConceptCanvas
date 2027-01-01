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
    private double _size = 130;
    private int _columns = 1;
    private double _cellWidth = 120, _cellHeight = 120;
    private Point _origin;
    private readonly Border _box = new() { BorderThickness = new Thickness(1), IsHitTestVisible = false, Opacity = .55 };

    private void InitCards()
    {

        Scroll.SizeChanged += (_, _) => LayoutCards();
        Scroll.PreviewMouseWheel += (_, e) =>
        {
            if (Keyboard.Modifiers != ModifierKeys.Control || _list) return;
            _size = Math.Clamp(_size + 10 * Math.Sign(e.Delta), 84, 210);
            LayoutCards();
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
            e.Handled = true;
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
        if (_slot >= 0 && !_busy) return;
        ShowArchive();
        Entries = InArchive ? [] : Results();
        RenderHome();
        if (!InArchive) BuildTags();
        _selection.Reset(keep ? Entries : null);
        Empty.Text = Entries.Count != 0 ? "" : _type != null || _filters.Count != 0 || Search.Text.Trim().Length != 0 ? "没有匹配的资源" :
            Location == Home ? new[] { "预览或插入图片后会显示在这里。", "还没有导入资源。", "暂无画布引用。" }[_feed] :
            Location == Pending ? "暂无待整理资源。没有指定存储位置的文件将在此显示。" :
            Location == Quick ? "右键目录可固定到快捷访问。" : Location == Recent ? "预览或插入图片后会显示在这里。" :
            InProject ? "暂无引用。右键全局图片可添加到项目。" : "此文件夹为空，可新建文档或导入文件。";
        UpdateAddress();
        ClearCards();
        LayoutCards();
        Scroll.ScrollToVerticalOffset(offset);
        PaintSelection();
    }

    private void ClearCards()
    {
        _visible.Clear();
        if (_slot < 0) Cards.Children.Clear();
        else
            for (int i = Cards.Children.Count - 1; i >= 0; i--)
                if (Cards.Children[i] != NewName) Cards.Children.RemoveAt(i);
    }

    private Rect Bounds(int i)
    {
        if (Creating && i >= 0) i++;
        return SlotBounds(i);
    }
    private Rect SlotBounds(int i) => new(i % _columns * _cellWidth + 3, i / _columns * _cellHeight + 3,
        Math.Max(1, _cellWidth - 6), _cellHeight - 6);

    private void LayoutCards()
    {
        if (_building || Scroll.ActualWidth <= 0) return;
        double width = Math.Max(1, Scroll.ActualWidth - SystemParameters.VerticalScrollBarWidth - 2);
        int columns = _list ? 1 : Math.Max(1, (int)(width / _size));
        double height = _list ? (Searching ? 66 : 46) : Math.Min(width, _size) * .76 + 42;
        if (_columns != columns || _cellWidth != width / columns || height != _cellHeight) ClearCards();
        _columns = columns;
        _cellWidth = width / columns;
        _cellHeight = height;
        Cards.Height = Math.Max(Scroll.ActualHeight, Math.Ceiling((Entries.Count + (Creating ? 1d : 0d)) / columns) * height);
        Realize();
        PositionName();
    }

    private void Scrolled(object sender, ScrollChangedEventArgs e) => Realize();

    // Realize only the viewport and one buffer row on each side.
    private void Realize()
    {
        if (_shell == null || Scroll.ActualWidth <= 0) return;
        int start = Math.Max(0, ((int)(Scroll.VerticalOffset / _cellHeight) - 1) * _columns - (Creating ? 1 : 0));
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
        if (entry.Text != null)
        {
            var glyph = Glyph("\uE8A5", (int)Math.Max(10, size * .62));
            glyph.Margin = new Thickness(0);
            glyph.Width = glyph.Height = size;
            glyph.TextAlignment = TextAlignment.Center;
            panel.Children.Add(glyph);
        }
        else if (entry.Image != null) panel.Children.Add(preview);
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
        if (_list && Searching)
        {
            panel.Children.RemoveAt(1);
            panel.Children.Add(ResultInfo(entry, Math.Max(1,rect.Width-size-24)));
        }
        else if (_list)
        {
            var name = (TextBlock)panel.Children[1];
            panel.Children.Remove(name);
            name.Width = double.NaN;
            var lines = new StackPanel { Width = Math.Max(1,rect.Width - size - 24), VerticalAlignment = VerticalAlignment.Center };
            lines.Children.Add(name);
            var subline = new TextBlock { Text = entry.Folder ? $"文件夹   ·   {ParentPath(entry.Path)}" : Describe(entry), Margin = new Thickness(10,1,0,0),
                FontSize = 11, TextTrimming = TextTrimming.CharacterEllipsis };
            subline.SetResourceReference(ForegroundProperty,"Brush.TextSecondary");
            lines.Children.Add(subline);
            panel.Children.Add(lines);
        }
        var card = new Button { Focusable = false, Content = panel, Width = rect.Width, Height = rect.Height, Padding = new Thickness(0),
            Tag = entry.Image, Style = (Style)FindResource("PanelAction"), ToolTip = entry.Image is { } info ?
                $"{entry.Label} · {info.Width} × {info.Height}\n{Describe(entry)}" : entry.Path };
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
                if (entry.Text != null) OpenDocument(entry.Text);
                else if (entry.Image == null) Navigate(entry.Path);
                else PreviewImage(entry);
            }
            else { Cards.Focus(); SelectEntry(index, Keyboard.Modifiers); }
        };
        card.PreviewMouseRightButtonDown += (_, _) =>
        {
            Cards.Focus();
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
            open.Click += (_, _) => { if (entry.Text != null) OpenDocument(entry.Text); else Navigate(entry.Path); };
            card.ContextMenu = PanelMenu.Create();
            card.ContextMenu.Items.Add(open);
            if (entry.Folder) AttachDestination(card, () => entry.Path);
        }
        if (entry.Text == null) EnableDrag(card, entry);
        var menu = card.ContextMenu!;
        int baseCount = menu.Items.Count;
        menu.Opened += (_, _) =>
        {
            while (menu.Items.Count > baseCount)
                menu.Items.RemoveAt(menu.Items.Count - 1);
            var selection = _selected.Contains(entry.Key) ? SelectedEntries() : [entry];
            AddCommands(menu, entry.Folder ? entry.Path : Location, selection);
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
        RefreshTools();
        Count.Text = (Search.Text.Trim().Length > 0 ? $"匹配 {Entries.Count} 项" : Location == Home ? $"{Entries.Count} 个资源" : $"{Entries.Count} 项") + (_selected.Count == 0 ? "" : $"   已选 {_selected.Count} 项");
    }

    private void ViewMenu(object sender, RoutedEventArgs e)
    {
        var owner = (Button)sender;
        var menu = PanelMenu.Create(owner);
        void Item(string name, bool active, Action run)
        {
            var option = PanelMenu.Item(name,check: active);
            option.Click += (_,_) => run();
            menu.Items.Add(option);
        }
        if (!InArchive)
        {
            void SetView(int size)
            {
                _list = size == 0;
                if (!_list) _size = size;
                ClearCards();
                LayoutCards();
            }
            Item("大缩略图", !_list && _size >= 165, () => SetView(190));
            Item("中缩略图", !_list && _size is >= 110 and < 165, () => SetView(130));
            Item("小缩略图", !_list && _size < 110, () => SetView(90));
            Item("详细列表", _list, () => SetView(0));
            menu.Items.Add(new Separator());
            Item("详细信息窗格", _pane == "详情", () => ToggleDetails(owner,e));
        }
        Item(ActualWidth - InspectorWidth.Width.Value < 540 ? "浏览目录…" : "导航窗格",
            Tree.Visibility == Visibility.Visible, () => ToggleFolders(owner,e));
        menu.IsOpen = true;
    }

    private void SortMenu(object sender, RoutedEventArgs e)
    {
        var menu = PanelMenu.Create((Button)sender);
        foreach (string label in new[] { "默认顺序", "名称  A → Z", "名称  Z → A", "文件类型", "像素数从高到低", "引用画布数从多到少" })
        {
            int index = menu.Items.Count;
            var item = PanelMenu.Item(label, check: _order == index);
            item.Click += (_, _) => { _order = index; Display(keep: true); };
            menu.Items.Add(item);
        }
        menu.IsOpen = true;
    }

    internal bool MoveSelection(Key key, ModifierKeys modifiers)
    {
        if (Entries.Count == 0 || (modifiers & ~ModifierKeys.Shift) != 0) return false;
        int current = _selection.Cursor;
        int next = key switch
        {
            Key.Left => current-1, Key.Right => current+1,
            Key.Up => current-_columns, Key.Down => current+_columns,
            Key.Home => 0, Key.End => Entries.Count-1, _ => int.MinValue
        };
        if (next == int.MinValue) return false;
        next = current < 0 && key != Key.End ? 0 : Math.Clamp(next,0,Entries.Count-1);
        Cards.Focus();
        SelectEntry(next,modifiers);
        var bounds = Bounds(next);
        if (bounds.Top < Scroll.VerticalOffset) Scroll.ScrollToVerticalOffset(bounds.Top);
        else if (bounds.Bottom > Scroll.VerticalOffset + Scroll.ViewportHeight)
            Scroll.ScrollToVerticalOffset(bounds.Bottom - Scroll.ViewportHeight);
        return true;
    }

    private void BrowseKey(object sender, KeyEventArgs e)
    {
        var key = e.Key switch { Key.System => e.SystemKey, Key.ImeProcessed when e.OriginalSource is not TextBox => e.ImeProcessedKey, _ => e.Key };
        if (_slot >= 0 && key == Key.Escape)
        {
            e.Handled = true;
            if (!_busy) { EndNaming(); Cards.Focus(); }
            return;
        }
        if (_slot >= 0 && key == Key.Enter && !NewName.IsKeyboardFocusWithin && e.OriginalSource is not TextBox)
        {
            e.Handled = true;
            FinishThen(() => Cards.Focus());
            return;
        }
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
        else if (key == Key.Escape && Search.IsKeyboardFocusWithin)
        {
            if (Search.Text.Length > 0) Search.Clear();
            else if (InArchive) MoreActions.Focus(); else Cards.Focus();
        }
        else if (e.OriginalSource is TextBox) return;
        else if (Searching && key == Key.Escape) EndSearch();
        else if (InArchive || _slot >= 0) return;
        else if (Cards.IsKeyboardFocusWithin && MoveSelection(key,Keyboard.Modifiers)) { }
        else if (Inspector.IsKeyboardFocusWithin) return;
        else if ((Keyboard.Modifiers == ModifierKeys.Control && key is Key.Z or Key.Y) ||
            Keyboard.Modifiers == (ModifierKeys.Control | ModifierKeys.Shift) && key == Key.Z)
        {
            if (!e.IsRepeat) _ = ReplayAsync(key == Key.Y || Keyboard.Modifiers.HasFlag(ModifierKeys.Shift));
        }
        else if (Tree.IsKeyboardFocusWithin)
        {
            if (Keyboard.Modifiers.HasFlag(ModifierKeys.Control) && key is Key.V or Key.N)
            {
                e.Handled = HandleFileKey(key,[]);
                return;
            }
            if (Tree.SelectedItem is TreeViewItem { Tag: string path } && path == Location && HandleFileKey(key,[new Entry(NameOf(path),path)]))
                e.Handled = true;
            return;
        }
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
        else if (key == Key.Enter && Cards.IsKeyboardFocusWithin && _selection.Cursor >= 0 && _selection.Cursor < Entries.Count)
        {
            var entry = Entries[_selection.Cursor];
            if (entry.Text != null) OpenDocument(entry.Text);
                else if (entry.Image == null) Navigate(entry.Path); else PreviewImage(entry);
        }
        else return;
        e.Handled = true;
    }
}
