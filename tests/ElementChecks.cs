using ConceptCanvas.Shell;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Controls.Primitives;
using System.Windows.Media.Imaging;
using Point = System.Windows.Point;
using static ConceptCanvas.CanvasEditor.ElementChecks;

namespace ConceptCanvas.CanvasEditor;

internal static class ElementChecks
{
    internal static void Check(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }

    private static void Reject<T>(Action action) where T : Exception
    {
        try { action(); }
        catch (T) { return; }
        throw new InvalidOperationException("未拒绝无效操作 " + typeof(T).Name);
    }

    internal static void Run(MainWindow window, MainWindowViewModel vm, Action<Task> wait)
    {
        string root = Directory.CreateDirectory("元素检查").FullName;
        string old = Path.Combine(root, "旧版.ccanvas");
        var id = Guid.NewGuid();
        var other = Guid.NewGuid();
        string original = $$"""
            {"Version":1,"Nodes":[{"Id":"{{id}}","Name":"旧港","Body":"钟楼","X":1,"Y":2},
            {"Id":"{{other}}","Name":"渡口","Body":"","X":5,"Y":6}],
            "Edges":[{"From":"{{id}}","To":"{{other}}","Label":"相邻"}],"CenterX":6,"CenterY":7,"Zoom":1.5}
            """;
        File.WriteAllText(old, original);
        wait(vm.OpenLocalFileAsync(old));
        var legacy = (CanvasPageController)((CanvasPageView)vm.CurrentPage!).DataContext;
        Check(File.ReadAllText(old) == original && legacy.Edges.Single().From.Id == id, "打开时改写旧文件");
        legacy.SaveTo(old);
        var upgraded = CanvasFile.Read(old);
        Check(upgraded.CanvasId == legacy.CanvasId && upgraded.Nodes[0].Body == "钟楼" &&
            upgraded.Edges.Single().To.Id == other && upgraded.Zoom == 1.5, "旧画布升级丢失数据");
        string copy = Path.Combine(root, "另存.ccanvas");
        legacy.SaveTo(copy);
        Check(legacy.CanvasId != upgraded.CanvasId && CanvasFile.Read(old).CanvasId == upgraded.CanvasId, "另存共用 ID");
        string duplicate = Path.Combine(root, "复制.ccanvas");
        MainWindow.CopyEntry(copy, duplicate, false);
        Check(CanvasFile.Read(duplicate).CanvasId != legacy.CanvasId, "复制未分配新 ID");
        wait(vm.Navigation.CloseTabAsync(vm.TabManager.SelectedItem!));
        Console.WriteLine("PASS  v1 打开不改写、升级、另存和复制");

        var node = new CanvasBlockItem { Id = id, Name = "沈岚", Body = "守塔人", X = -70, Y = -150 };
        var photo = new CanvasImage { Id = id, ResourceId = Guid.NewGuid(), X = -240, Y = 25, Width = 140, Height = 110 };
        var table = new CanvasTable { Id = id, X = 62, Y = 25, ColumnWidths = [82, 95],
            RowHeights = [32, 32, 32], Cells = [["物件", "去向"], ["钥匙", "钟楼"], ["旧信", "渡口"]] };
        string mixed = Path.Combine(root, "混合.ccanvas");
        CanvasFile.Write(mixed, [node, photo, table],
            [new(node, photo, "立绘"), new(node, table, "随身物件"), new(photo, table, "物件清单")], 0, 0, 1);
        var invalid = Path.Combine(root, "无效.ccanvas");
        if (Environment.GetEnvironmentVariable("CC_MIXED_FILE") is string sample)
            File.Copy(mixed, sample, overwrite: false);
        var raw = File.ReadAllText(mixed);
        foreach (var bad in new[] { raw.Replace("\"Image\"", "\"Unknown\""),
            raw.Replace("\"Type\":\"Concept\",\"Id\"", "\"Id\""),
            raw.Replace("\"Version\":2", "\"Version\":99"),
            raw.Replace("\"Cells\":[[", "\"Cells\":[null,[") })
        {
            Check(raw != bad, "测试未修改格式");
            File.WriteAllText(invalid, bad);
            Reject<InvalidDataException>(() => CanvasFile.Read(invalid));
        }
        File.Delete(invalid);
        var before = File.ReadAllBytes(mixed);
        Reject<InvalidDataException>(() => CanvasFile.Write(mixed, [node, node], [], 0, 0, 1));
        Reject<InvalidDataException>(() => CanvasFile.Write(mixed, [node], [new(node, photo, "断开")], 0, 0, 1));
        Check(before.SequenceEqual(File.ReadAllBytes(mixed)), "验证失败覆盖了源文件");
        wait(window.ReadFolderAsync(root));
        window.Query.Text = "物件清单";
        wait(window.SearchAsync());
        var hit = window.Matches.Items.Cast<MainWindow.Hit>().Single();
        Check(hit.FromType == ElementType.Image && hit.ToType == ElementType.Table, "关系搜索丢失端点类型");
        wait(window.JumpAsync(hit));
        var view = (CanvasPageView)vm.CurrentPage!;
        var model = (CanvasPageController)view.DataContext;
        Reject<ArgumentException>(() => model.Connect(model.Elements[0], photo, "跨图"));
        Reject<ArgumentException>(() => model.Connect(model.Elements[0], model.Elements[0], "自连"));
        Reject<ArgumentException>(() => model.AddElement(node));
        Check(model.Elements.Count == 3 && model.Edges.Count == 3, "跨类型同 ID 冲突");
        Check(view.Details.NoSelection.Text.Contains("连接关系"), "搜索没有定位到关系");
        window.Query.Clear();
        view.ActualSize();
        var preview = new Workspace.DefaultPageFactory().Create(Workspace.PageDefinition.ResourceManager,
            Guid.NewGuid(), new Workspace.PageState());
        wait(preview.InitializeAsync());
        Check(preview.View is ResourceManagement.ResourcePageView, "资源管理器未加载独立页面");
        wait(preview.DisposeAsync());
        view.CheckTableEditing();
        view.CheckElementInteractions(window);
        model.SaveTo(mixed);
        var result = CanvasFile.Read(mixed);
        Check(result.Elements.Length == 1 && result.Elements[0].Id == id && result.Edges.Count == 0, "删除后读回错误");
        wait(vm.Navigation.CloseTabAsync(vm.TabManager.SelectedItem!));
        Console.WriteLine("PASS  混合端点、跨类型同 ID、搜索、拖动、连线、低倍率限制、框选与删除");
    }
}

// Compiled only into the isolated test executable.
public partial class CanvasPageView
{
    internal void CheckTableEditing()
    {
        void KeyPress(Key key)
        {
            var args = new KeyEventArgs(Keyboard.PrimaryDevice, PresentationSource.FromVisual(this),
                Environment.TickCount, key) { RoutedEvent = Keyboard.PreviewKeyDownEvent };
            (Table?.Editor as UIElement ?? Viewport).RaiseEvent(args);
            Check(args.Handled, "未处理按键 " + key);
        }
        int initial = Page.Elements.Count;
        var cameraBefore = Camera.Matrix;
        Viewport.RaiseEvent(new MouseButtonEventArgs(Mouse.PrimaryDevice, Environment.TickCount, MouseButton.Left)
            { RoutedEvent = Mouse.PreviewMouseDownEvent });
        Check(!IsPlacing && _panning && _drag == MouseButton.Left, "默认左键没有进入平移");
        DragTo(_last + new Vector(36, 18));
        CompleteDrag(_last);
        Check(Camera.Matrix.OffsetX == cameraBefore.OffsetX + 36 && Page.Elements.Count == initial, "平移误建元素");
        ApplyCamera(cameraBefore);
        void ClickTool() => AddTool.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        void DoubleClickTool()
        {
            MouseButtonEventArgs Press(int clicks)
            {
                var down = new MouseButtonEventArgs(Mouse.PrimaryDevice, Environment.TickCount, MouseButton.Left)
                    { RoutedEvent = UIElement.PreviewMouseLeftButtonDownEvent };
                typeof(MouseButtonEventArgs).GetProperty(nameof(down.ClickCount))!.SetValue(down, clicks);
                AddTool.RaiseEvent(down);
                return down;
            }
            Press(1);
            ClickTool();
            Check(Press(2).Handled, "双击的第二次按下未被拦截");
        }

        ClickTool();
        Check(_placement == Placement.Once && _tool == ElementType.Concept && ToolChoices.IsVisible &&
            Page.Elements.Count == initial, "单击未选中并展开类型栏");
        DoubleClickTool();
        Check(_placement == Placement.Continuous && ToolChoices.IsVisible, "双击未切换到连续放置");
        var originalIcon = CurrentIcon.Data;
        PictureTool.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Check(IsPlacing && _tool == ElementType.Image && CurrentIcon.Data != originalIcon && ToolChoices.IsVisible,
            "切换图片工具后图标、选中或展开状态错误");
        TableTool.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Check(IsPlacing && _tool == ElementType.Table && ToolChoices.IsVisible, "切换表格时意外收起类型栏");
        Check(_placement == Placement.Continuous, "切换类型丢失放置模式");
        DoubleClickTool();
        Check(_placement == Placement.Once && ToolChoices.IsVisible, "双击未恢复单次");
        ClickTool();
        Check(!IsPlacing && !ToolChoices.IsVisible, "单击退出时未收起类型栏");
        DoubleClickTool();
        Check(_placement == Placement.Continuous && ToolChoices.IsVisible, "未选中时双击未启动连续模式");
        KeyPress(Key.Escape);
        Check(!IsPlacing && !ToolChoices.IsVisible && Page.Elements.Count == initial, "取消放置时状态错误");
        ClickTool();
        var drop = ViewCenter + new Vector(35, 15);
        PlaceTool(drop);
        UpdateLayout();
        Check(!IsPlacing && !ToolChoices.IsVisible && Table != null && (Camera.Transform(Table.Center) - drop).Length < 2,
            "表格未按落点放置");
        Check(TryDeleteSelection(), "放置后的测试表格无法删除");
        ClickTool();
        DoubleClickTool();
        Check(_placement == Placement.Continuous, "双击主按钮丢失连续模式");
        PlaceTool(drop);
        Check(IsPlacing && TryDeleteSelection(), "首次连续放置后工具退出");
        PlaceTool(drop);
        Check(IsPlacing && TryDeleteSelection(), "无法连续放置表格");
        KeyPress(Key.Escape);
        Check(!IsPlacing, "Esc 未退出连续放置");
        ClickTool();
        ConceptTool.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Viewport.RaiseEvent(new MouseButtonEventArgs(Mouse.PrimaryDevice, Environment.TickCount, MouseButton.Left)
            { RoutedEvent = Mouse.PreviewMouseDownEvent });
        CommitTitle();
        Check(!IsPlacing && Details.CurrentConcept != null, "未恢复单次放置");
        Check(TryDeleteSelection() && Details.CurrentConcept == null, "删除概念后仍可编辑其正文");
        Console.WriteLine("PASS  单次与连续放置、删除当前概念清空正文");
        Console.WriteLine("PASS  添加工具单击展开与退出、双击切换模式、类型切换、放置、取消和资源管理器名称");
        ClickTool();
        TableTool.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        PlaceTool(ViewCenter);
        UpdateLayout();
        var card = Table!;
        var data = card.Model;
        Check(data.Cells.Length == 3 && data.ColumnWidths.Length == 3 && TableTools.IsVisible, "表格创建失败");
        Check(Details.NoSelection.Text.Contains("表格"), "无概念时缺少表格提示");
        data.Cells[0][0] = "已有文字";
        KeyPress(Key.Enter);
        UpdateLayout();
        Check(card.Editor!.IsKeyboardFocused, "单元格编辑器未获得焦点");
        Check(card.Editor.SelectionLength == 0 && card.Editor.CaretIndex == 4 &&
            card.Editor.CaretBrush == FindResource("Brush.TabHighlight") &&
            card.Editor.SelectionBrush == FindResource("Brush.TabHighlight"), "单元格光标或选区颜色错误");
        Check(card.Editor.ContextMenu.Style == FindResource("TopBarMenuContextMenuStyle") &&
            card.MenuAction("插入").Style == FindResource("TopBarMenuItemStyle"), "单元格菜单未应用主题");
        var themes = Application.Current.Resources.MergedDictionaries;
        var night = new ResourceDictionary
            { Source = new Uri("/ConceptCanvas;component/Resources/Themes/Colors/Night.xaml", UriKind.Relative) };
        themes.Add(night);
        try
        {
            UpdateLayout();
            Check(card.Editor.CaretBrush == night["Brush.TabHighlight"] &&
                card.Editor.SelectionBrush == night["Brush.TabHighlight"], "切换暗色主题后未更新光标和选区");
            var menu = card.Editor.ContextMenu;
            menu.IsOpen = true;
            try
            {
                menu.UpdateLayout();
                Check(menu.Background == night["Brush.TopBarBackground"], "编辑菜单未使用暗色背景");
                Check(menu.Items.OfType<MenuItem>().All(item => item.Style == FindResource("TopBarMenuItemStyle")),
                    "编辑菜单项未使用主题");
            }
            finally { menu.IsOpen = false; }
        }
        finally { themes.Remove(night); }
        card.Pick(0, 0, true, new Point(7, 16));
        UpdateLayout();
        Check(card.Editor!.CaretIndex < 4 && card.Editor.SelectionLength == 0, "双击位置未用于定位光标");
        card.Editor.Text = "角色";
        KeyPress(Key.Tab);
        Check(card.Column == 1 && card.Row == 0 && data.Cells[0][0] == "角色", "Tab 切格丢失内容");
        card.Editor!.Text = "地点";
        KeyPress(Key.Escape);
        Check(card.Editor == null && card.Inside && !TryDeleteSelection(), "编辑时误删整表");
        KeyPress(Key.Delete);
        Check(data.Cells[0][1] == "" && Page.Elements.Contains(data), "删除单元格内容失败");
        KeyPress(Key.Escape);
        Check(!card.Inside && Table == card, "Esc 没有退回整表选择");
        AddBoth.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        UpdateLayout();
        Check(data.Cells.Length == 4 && data.ColumnWidths.Length == 4, "加号未生效");
        Check(card.Divider(new Point(card.Cells.ActualWidth, 10), 1) == (true, 3) &&
            card.Divider(new Point(10, card.Cells.ActualHeight), 1) == (false, 3), "外侧分隔线无法命中");
        SetScale(ViewCenter, .5);
        foreach (bool left in new[] { false, true })
        foreach (bool top in new[] { false, true })
        {
            var hit = new Point(left ? -2 : card.Cells.ActualWidth + 2, top ? -2 : card.Cells.ActualHeight + 2);
            Check(card.Corner(hit, .5) == (left, top), "网格四角命中错误");
            double x = data.X, y = data.Y;
            BeginCorner(card, left, top, new Point());
            DragTo(new Point(left ? -10 : 10, top ? -5 : 5));
            Check(data.ColumnWidths[left ? 0 : 3] == 132 && data.RowHeights[top ? 0 : 3] == 50 &&
                  data.X == x - (left ? 20 : 0) && data.Y == y - (top ? 10 : 0), "角点拉伸未固定对角");
            DragTo(new Point());
            EndDrag();
        }
        _divider = (true, 3, 112, new Point());
        ResizeAxis(card, new Point(20, 0));
        _divider = (false, 3, 40, new Point());
        ResizeAxis(card, new Point(0, 10));
        _divider = null;
        Check(data.ColumnWidths[3] == 152 && data.RowHeights[3] == 60, "缩放时末行末列调整错误");
        card.Pick(1, 1, false);
        PasteCells(card, "人物\t地点\r\n沈岚\t\"钟楼\n渡口\"\r\n");
        Check(data.Cells[2][1] == "沈岚" && data.Cells[2][2] == "钟楼\n渡口", "二维粘贴失败");
        Check(!data.Paste(2, 1, "破坏\t" + new string('字', 501)) && data.Cells[2][1] == "沈岚", "越限粘贴部分写入");
        ChangeAxis(card, true, 1, true);
        ChangeAxis(card, false, 1, true);
        Check(data.Cells[3][2] == "沈岚", "中间插入覆盖单元格");
        ChangeAxis(card, true, 1, false);
        ChangeAxis(card, false, 1, false);
        card.Pick(1, 0, true);
        card.Editor!.Text = "白塔";
        SetScale(ViewCenter, .4);
        Check(!card.Inside && !TableTools.IsVisible && !TryDeleteSelection() && data.Cells[1][0] == "白塔",
            "跨低倍率阈值丢失输入或未锁定");
        ActualSize();
        ResourcesForTables.CopyTable(data);
        var copy = ResourcesForTables.TableCopy()!;
        copy.Cells[1][0] = "副本";
        copy.ColumnWidths[0] = 50;
        Check(copy.Id != data.Id && data.Cells[1][0] == "白塔" && data.ColumnWidths[0] == 112 &&
            ResourcesForTables.TableCopy()!.Cells[1][0] == "白塔", "表格副本共享数组");
        Check(copy.Paste(3, 3, "甲\t乙\n丙\t丁") && copy.Cells[4][4] == "丁" &&
            copy.ColumnWidths.Length == 5 && copy.RowHeights.Length == 5 && data.Cells.Length == 4, "粘贴扩展失败");
        var full = CanvasTable.Blank(20, 10);
        Check(!full.ChangeAxis(false, 10, true) && !full.Paste(19, 9, "甲\t乙") &&
            full.Cells.Length == 20 && full.Cells[19][9] == "", "超出 200 格仍可写入");
        var nearlyFull = CanvasTable.Blank(19, 9);
        nearlyFull.RowHeights[0] = 875;
        Check(!nearlyFull.AppendBoth() && nearlyFull.ColumnWidths.Length == 9 && nearlyFull.RowHeights.Length == 19,
            "行高超限时只追加了一列");
        var one = CanvasTable.Blank(1, 1);
        Check(!one.ChangeAxis(false, 0, false) && !one.ChangeAxis(true, 0, false), "误删最后一行或列");
        var path = Path.GetFullPath("表格回读.ccanvas");
        CanvasFile.Write(path, [data, copy], [], 0, 0, 1);
        var saved = (CanvasTable)CanvasFile.Read(path).Elements[0];
        Check(saved.Cells[2][1] == "沈岚" && saved.ColumnWidths[3] == 152 && saved.RowHeights[3] == 60, "表格回读失败");
        Check(TryDeleteSelection(), "退出编辑后不能删除表格");
        Console.WriteLine("PASS  表格创建、编辑、Tab、Esc、增删行列、调整、二维粘贴、副本、低倍率与回读");
    }

    private void CheckReadingSpeed(ImageElementView photo)
    {
        var body = Details.BodyEditor;
        string old = body.Text;
        body.Text = string.Concat(Enumerable.Range(0, 600).Select(n =>
            $"## 第 {n} 节\n\n这是**雾港**的一段文字。守塔人走过长桥，海风吹动他的衣摆。天色渐暗，远处的灯塔亮了。\n\n"));
        UpdateLayout();
        var watch = System.Diagnostics.Stopwatch.StartNew();
        void Tick() => Dispatcher.Invoke(() => { }, System.Windows.Threading.DispatcherPriority.ApplicationIdle);
        Details.ToggleReading();
        long render = watch.ElapsedMilliseconds;
        Check(body.IsVisible || Details.LongReader.IsVisible, "阅读准备期间出现空白");
        while (!Details.PendingReading.IsCompleted) Tick();
        Details.PendingReading.GetAwaiter().GetResult();
        UpdateLayout();
        Tick();
        long open = watch.ElapsedMilliseconds;
        var scroll = Details.LongScroll;
        var bar = (System.Windows.Controls.Primitives.ScrollBar)scroll.Template.FindName("PART_VerticalScrollBar", scroll);
        var track = (System.Windows.Controls.Primitives.Track)bar.Template.FindName("PART_Track", bar);
        Console.WriteLine($"FIRST offset={scroll.VerticalOffset} height={scroll.ExtentHeight} thumb={track.Thumb.ActualHeight}");
        if (Environment.GetEnvironmentVariable("CC_FIRST") is string first)
        {
            var bmp = new RenderTargetBitmap((int)ActualWidth, (int)ActualHeight, 96, 96,
                System.Windows.Media.PixelFormats.Pbgra32);
            bmp.Render(this);
            var png = new PngBitmapEncoder();
            png.Frames.Add(BitmapFrame.Create(bmp));
            using var file = File.Create(first);
            png.Save(file);
        }
        var container = (ContentPresenter)Details.LongReader.ItemContainerGenerator.ContainerFromIndex(0);
        var firstBox = (RichTextBox)System.Windows.Media.VisualTreeHelper.GetChild(container, 0);
        var firstText = new System.Windows.Documents.TextRange(firstBox.Document.ContentStart, firstBox.Document.ContentEnd).Text;
        Check(firstBox.IsVisible && firstText.Contains("第 0 节") && scroll.VerticalOffset < 1, "首次阅读未显示开头");
        Check(track.Thumb.ActualHeight == 48, "长正文滑块过短");
        firstBox.RaiseEvent(new MouseWheelEventArgs(Mouse.PrimaryDevice, Environment.TickCount, -120)
            { RoutedEvent = Mouse.PreviewMouseWheelEvent });
        Tick();
        Check(scroll.VerticalOffset > 140, "滚轮步长过小");
        double wheelOffset = scroll.VerticalOffset;
        track.Thumb.RaiseEvent(new DragStartedEventArgs(0, 0) { RoutedEvent = Thumb.DragStartedEvent });
        track.Thumb.RaiseEvent(new DragDeltaEventArgs(0, 30) { RoutedEvent = Thumb.DragDeltaEvent });
        track.Thumb.RaiseEvent(new DragCompletedEventArgs(0, 30, false) { RoutedEvent = Thumb.DragCompletedEvent });
        Tick();
        Check(scroll.VerticalOffset > wheelOffset, "滑块拖动未生效");
        watch.Restart();
        for (int j = 0; j < 40; j++)
        {
            scroll.ScrollToVerticalOffset(70 * j);
            UpdateLayout();
            Tick();
        }
        Console.WriteLine($"PERF render={render}ms open={open}ms scroll40={watch.ElapsedMilliseconds}ms offset={scroll.VerticalOffset}");
        Console.WriteLine($"EXTENT {scroll.ExtentHeight} viewport {scroll.ViewportHeight}");
        double offset = scroll.VerticalOffset;
        var parts = Details.LongReader.ItemsSource;
        Details.ToggleReading();
        UpdateLayout();
        watch.Restart();
        Details.ToggleReading();
        UpdateLayout();
        Tick();
        Console.WriteLine($"PERF cached={watch.ElapsedMilliseconds}ms");
        Check(Details.LongReader.ItemsSource == parts && Math.Abs(scroll.VerticalOffset - offset) < 1,
            "切换模式时未保留排版缓存或阅读位置");
        SelectElement(photo);
        UpdateLayout();
        Check(Details.Reading && Details.LongReader.ItemsSource == parts &&
              Math.Abs(scroll.VerticalOffset - offset) < 1, "选中图片切换了阅读内容或位置");
        var table = World.Children.OfType<TableElementView>().Single();
        SelectElement(table);
        table.Pick(1, 0, true);
        UpdateLayout();
        Check(Details.Reading && Details.LongReader.ItemsSource == parts &&
              Math.Abs(scroll.VerticalOffset - offset) < 1, "表格编辑切换了阅读内容或位置");
        table.Exit();
        if (Environment.GetEnvironmentVariable("CC_READING") is string output)
        {
            var bmp = new RenderTargetBitmap((int)ActualWidth, (int)ActualHeight, 96, 96,
                System.Windows.Media.PixelFormats.Pbgra32);
            bmp.Render(this);
            var png = new PngBitmapEncoder();
            png.Frames.Add(BitmapFrame.Create(bmp));
            using var file = File.Create(output);
            png.Save(file);
        }
        Check(scroll.VerticalOffset > 2000 && scroll.ExtentHeight > 10000, "长正文无法滚动");
        scroll.ScrollToBottom();
        UpdateLayout();
        Tick();
        int realized = Enumerable.Range(0, Details.LongReader.Items.Count)
            .Count(n => Details.LongReader.ItemContainerGenerator.ContainerFromIndex(n) != null);
        Check(realized > 0 && realized < Details.LongReader.Items.Count &&
            Details.LongReader.ItemContainerGenerator.ContainerFromIndex(Details.LongReader.Items.Count - 1) != null,
            "长正文没有虚拟化或无法跳至末尾");
        Details.ToggleReading();
        body.Text += "已修改";
        Check(Details.LongReader.ItemsSource == null, "正文变化未失效");
        Details.ToggleReading();
        Details.ToggleReading();
        while (!Details.PendingReading.IsCompleted) Tick();
        Check(!Details.Reading && body.IsVisible, "取消后异步结果覆盖编辑模式");
        body.Text = old;
    }

    internal void CheckElementInteractions(MainWindow window)
    {
        var concept = World.Children.OfType<ConceptNodeView>().Single();
        var photo = World.Children.OfType<ImageElementView>().Single();
        var table = World.Children.OfType<TableElementView>().Single();
        SelectElement(concept);
        EditTitle(concept);
        _editor!.Text = "沈岚 · 守塔人";
        CommitTitle();
        Check(Details.BodyEditor.Text == "守塔人" && concept.Node.Name.Contains("守塔人"), "标题编辑错误");
        BeginPan(MouseButton.Left, ViewCenter);
        CompleteDrag(ViewCenter);
        Check(_selected == null && Details.CurrentConcept == concept.Node && Details.BodyEditor.Text == "守塔人",
            "单击空白处丢失正文");
        window.CloseRightButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Check(!DetailsVisible, "关闭正文按钮未生效");
        SelectElement(photo);
        Check(!DetailsVisible, "图片不应展开正文");
        SelectElement(concept);
        UpdateLayout();
        Check(DetailsVisible && Details.CurrentConcept == concept.Node, "重新展开后丢失正文");
        window.CloseRightButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        concept.RaiseEvent(new MouseButtonEventArgs(Mouse.PrimaryDevice, Environment.TickCount, MouseButton.Left)
            { RoutedEvent = Mouse.PreviewMouseDownEvent });
        EndDrag();
        UpdateLayout();
        Check(DetailsVisible && Details.BodyEditor.Text == "守塔人", "重选同一概念未恢复正文");
        CheckReadingSpeed(photo);
        SelectElement(photo);
        UpdateLayout();
        var before = photo.Width;
        var wheel = new MouseWheelEventArgs(Mouse.PrimaryDevice, 0, 120)
            { RoutedEvent = Mouse.PreviewMouseWheelEvent, Source = photo.Grip };
        var dispatch = typeof(MainWindow).GetMethod("TryHandleCtrlWheel",
            System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!;
        Check((bool)dispatch.Invoke(window, [wheel])! && photo.Width > before, "主窗口未分发图片缩放");
        HandleImageWheel(photo, -120);
        Check(Math.Abs(photo.Width - before) < .001, "图片无法缩小");
        UpdateLayout();
        var corner = photo.Grip.TranslatePoint(new Point(6, 6), Viewport);
        Check(Viewport.InputHitTest(corner) == photo.Grip, "图片手柄命中失败");
        var origin = photo.Model.X;
        BeginResize(photo, corner);
        DragTo(corner + new Vector(40, 40));
        Check(photo.Width > before && photo.Model.X == origin, "手柄拖动错误");
        DragTo(corner);
        EndDrag();
        UpdateLayout();
        Check(Details.BodyEditor.Text == "守塔人" && Details.TitleLabel.Text == concept.Node.Name, "选中图片切换正文");
        SelectElement(table);
        Check(Details.BodyEditor.Text == "守塔人" && Details.TitleLabel.Text == concept.Node.Name, "选中表格切换正文");
        FitElements();
        UpdateLayout();
        if (Environment.GetEnvironmentVariable("CC_MIXED") is string screenshot)
        {
            SetPlacement(Placement.Once);
            UpdateLayout();
            var visual = (FrameworkElement)window.Content;
            var bmp = new RenderTargetBitmap((int)visual.ActualWidth, (int)visual.ActualHeight, 96, 96,
                System.Windows.Media.PixelFormats.Pbgra32);
            bmp.Render(visual);
            var png = new PngBitmapEncoder();
            png.Frames.Add(BitmapFrame.Create(bmp));
            using var stream = File.Create(screenshot);
            png.Save(stream);
        }
        CancelPlacement();
        SetScale(ViewCenter, 0.5);
        Check(!HasMoveOnlySelection, "50% 误锁定表格");
        SetScale(ViewCenter, 0.4);
        Check(!TryDeleteSelection(), "低倍率删除表格");
        DropLink(Camera.Transform(photo.Center));
        Check(!RelationPanel.IsVisible, "低倍率表格发起连线");
        var initial = table.Element.X;
        _last = new Point(0, 0);
        _drag = MouseButton.Left;
        DragTo(new Point(4, 0));
        EndDrag();
        Check(Math.Abs(table.Element.X - initial - 10) < 0.001, "缩放下移动坐标错误");
        ActualSize();
        UpdateLayout();
        Check(HitElement(Viewport.InputHitTest(Camera.Transform(photo.Center)) as DependencyObject) == photo,
            "图片命中错误");
        DropLink(Camera.Transform(photo.Center));
        Check(RelationPanel.IsVisible && SourceName.Text == "表格" && TargetName.Text == "图片", "混合端点错误");
        RelationText.Text = "对应";
        ConfirmRelation(this, new RoutedEventArgs());
        Check(Page.Edges.Count == 4 && Page.Edges.Last().To == photo.Element, "反向连线失败");
        Page.SaveTo(Page.FilePath);
        var data = CanvasFile.Read(Page.FilePath);
        Check(data.Elements[1] is CanvasImage image && image.ResourceId == ((CanvasImage)photo.Element).ResourceId &&
            data.Elements[2] is CanvasTable saved && saved.Cells[1][0] == "钥匙" &&
            data.Edges.Last().From == saved && data.Edges.Last().To == image, "混合元素回读错误");
        Check(Links.Children.OfType<CanvasEdgeView>().Where(l => l.From == photo || l.From == table)
            .Select(l => l.LabelCenter).Distinct().Count() == 2, "同 ID 反向连线重叠");
        SelectElement(null);
        _boxOrigin = Camera.Transform(new Point(-260, 10));
        CompleteDrag(Camera.Transform(new Point(280, 160)));
        Check(_boxedElements.Count == 2 && TryDeleteSelection() && Page.Elements.Single() == concept.Element &&
            Page.Edges.Count == 0 && Links.Children.Count == 0, "框选删除残留或误删");
    }
}
