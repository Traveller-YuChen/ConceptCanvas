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
        Check(hit.Relation is { From.Type: ElementType.Image, To.Type: ElementType.Table }, "关系搜索丢失端点类型");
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
        view.CheckPointerHistory(window);
        view.CheckHistoryScopes(window, vm, wait);
        view.CheckEditingBoundaries(window, vm, wait);
        view.CheckCellClipboard();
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
    internal void CheckPointerHistory(MainWindow window)
    {
        void Escape(UIElement target)
        {
            var args = new KeyEventArgs(Keyboard.PrimaryDevice, PresentationSource.FromVisual(this),
                Environment.TickCount, Key.Escape) { RoutedEvent = Keyboard.PreviewKeyDownEvent };
            target.RaiseEvent(args);
            UpdateLayout();
            Check(args.Handled, "未处理 Esc");
        }
        window.Activate();
        Viewport.Focus();
        var card = World.Children.OfType<ConceptNodeView>().Single();
        var node = card.Node;
        var x = node.X;
        var start = ViewCenter;
        var tiny = start + new Vector(0.5, 0);
        void PressConcept()
        {
            card.RaiseEvent(new MouseButtonEventArgs(Mouse.PrimaryDevice, Environment.TickCount, MouseButton.Left)
                { RoutedEvent = Mouse.PreviewMouseDownEvent });
            Check(_selected == card && _drag == MouseButton.Left, "概念框未选中");
        }
        if (DetailsVisible) TogglePanel();
        Details.ClearConcept();
        PressConcept();
        var origin = _last;
        DragTo(origin + new Vector(24, 0));
        Check(!DetailsVisible && Details.CurrentConcept == null && node.X != x, "拖动展开了已关闭的右栏");
        DragTo(origin);
        CompleteDrag(origin);
        Check(!DetailsVisible && Details.CurrentConcept == null, "折返拖动被误判为单击");
        PressConcept();
        CompleteDrag(_last);
        Check(DetailsVisible && Details.CurrentConcept == node, "单击已选中概念未打开详情");
        var shown = Page.Add(460, 230);
        shown.Body = "此处不应变化";
        SelectElement(AddCard(shown));
        PressConcept();
        CompleteDrag(_last + new Vector(24, 0));
        Check(Details.CurrentConcept == shown && node.X != x, "快速拖动替换了右栏正文");
        Check(NavigateHistory(false) && node.X == x, "快速拖动无法撤销");
        PressConcept();
        Escape(Viewport);
        Check(Details.CurrentConcept == shown, "取消拖动替换了详情");
        window.ShowDetailsOnDrag = true;
        PressConcept();
        DragTo(_last + new Vector(24, 0));
        Check(Details.CurrentConcept == node, "打开拖动跟随后没有显示详情");
        Escape(Viewport);
        window.ShowDetailsOnDrag = false;
        Check(NavigateHistory(false) && !Page.Elements.Contains(shown), "无法撤销临时测试节点");
        Console.WriteLine("PASS  拖动概念保留右栏、折返、快速拖动、单击显示与跟随开关");
        SelectElement(card);
        StartDrag(MouseButton.Left, start);
        Check(_drag != null, "未捕获鼠标");
        DragTo(tiny);
        CompleteDrag(tiny);
        Check(node.X == x && Page.SaveStatus == "已保存", "轻微移动误拖动");
        window.UseDragThreshold = false;
        StartDrag(MouseButton.Left, start);
        DragTo(tiny);
        Check(node.X != x, "关闭阈值后拖动仍受限");
        Escape(Viewport);
        window.UseDragThreshold = true;
        Check(node.X == x && !NavigateHistory(false), "取消移动污染历史");
        var camera = Camera.Matrix;
        Details.ShowSource();
        UpdateLayout();
        var body = Details.BodyEditor;
        body.Focus();
        Check(body.IsKeyboardFocused, "正文未获得焦点");
        Viewport.RaiseEvent(new MouseButtonEventArgs(Mouse.PrimaryDevice, Environment.TickCount, MouseButton.Middle)
            { RoutedEvent = Mouse.PreviewMouseDownEvent });
        DragTo(_last + new Vector(12, 8));
        Check(camera != Camera.Matrix && body.IsKeyboardFocused && _selected == card, "中键平移干扰正文编辑");
        Escape(body);
        Check(body.IsKeyboardFocused && Camera.Matrix == camera, "取消中键平移丢失正文焦点");
        BeginPan(MouseButton.Middle, start);
        CompleteDrag(start + new Vector(24, 12));
        Check(Camera.Matrix != camera && body.IsKeyboardFocused, "中键快速平移未采用松开位置");
        ApplyCamera(camera);
        var original = node.Body;
        body.AppendText("续写");
        Viewport.Focus();
        Check(node.Body != original && NavigateHistory(false, node) && node.Body == original && body.Text == original,
            "正文撤销未同步右栏");
        SelectElement(card);
        BeginPan(MouseButton.Left, start);
        DragTo(tiny);
        Check(_selected == null && Camera.Matrix != camera, "空白平移未立即响应");
        Escape(Viewport);
        Check(Camera.Matrix == camera, "取消平移未恢复视角");
        window.ClearSelectionOnPan = false;
        SelectElement(card);
        BeginPan(MouseButton.Left, start);
        DragTo(tiny);
        CompleteDrag(tiny);
        Check(_selected == card && node.X == x, "保留选择设置失效");
        ApplyCamera(camera);
        BeginPan(MouseButton.Left, start);
        CompleteDrag(start);
        Check(_selected == null, "单击空白未取消选择");
        window.ClearSelectionOnPan = true;
        Console.WriteLine("PASS  拖动阈值、空白平移偏好、Esc 回滚位置和视角");

        SelectElement(card);
        StartDrag(MouseButton.Left, start);
        DragTo(start + new Vector(30, 0));
        DragTo(start + new Vector(50, 0));
        CompleteDrag(_last);
        var moved = node.X;
        Check(moved != x && Page.SaveStatus == "未保存", "拖动未提交");
        Check(NavigateHistory(false) && node.X == x && Page.SaveStatus == "已保存", "拖动未合并为一步");
        ToolArrow.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        PlacementMode.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        AddTool.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        PlaceTool(ViewCenter);
        Check(Page.Elements.Count == 4 && Page.SaveStatus == "未保存", "放置未立即创建概念");
        _editor!.Text = "放弃标题";
        Escape(_editor);
        Check(IsPlacing && Page.Elements[^1].Caption == "新概念" && !NavigateHistory(true), "Esc 误删新概念或保留旧分支");
        Escape(Viewport);
        Check(!IsPlacing && NavigateHistory(false) && Page.Elements.Count == 3 && NavigateHistory(true) &&
            Page.Elements[^1].Caption == "新概念", "创建不能单步撤销或重做");
        Check(NavigateHistory(false), "无法回到保存点");
        Check(_placement == Placement.Continuous, "取消放置改变了连续模式");
        ToolArrow.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        PlacementMode.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        ToolArrow.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        SelectElement(card);
        var links = Page.Edges.ToArray();
        Check(TryDeleteSelection() && Page.Edges.Count == 1 && !NavigateHistory(true), "新分支未清理重做");
        Check(NavigateHistory(false) && Page.Elements[0] == node && Page.Edges.SequenceEqual(links), "未恢复节点和关联线");
        Check(NavigateHistory(true) && Page.Edges.Count == 1 && NavigateHistory(false) &&
            Page.SaveStatus == "已保存", "删除重做或保存点错误");
        var image = World.Children.OfType<ImageElementView>().Single();
        SelectElement(image);
        var initial = Geometry.Read(image.Model);
        BeginResize(image, start);
        DragTo(start + new Vector(45, 40));
        Check(!initial.Matches(Geometry.Read(image.Model)), "图片尺寸未改变");
        Escape(Viewport);
        Check(initial.Matches(Geometry.Read(image.Model)) && image.Width == initial.Width, "图片尺寸没有还原");
        BeginResize(image, start);
        CompleteDrag(start + new Vector(45, 40));
        Check(image.Model.Width != initial.Width && !GestureActive, "图片快速缩放未提交");
        Check(NavigateHistory(false) && initial.Matches(Geometry.Read(image.Model)), "快速缩放未一步撤销");
        var grid = World.Children.OfType<TableElementView>().Single();
        SelectElement(grid);
        var size = Geometry.Read(grid.Model);
        StartDrag(MouseButton.Left, start);
        BeginCorner(grid, true, true, start);
        DragTo(start - new Vector(22, 20));
        Check(!size.Matches(Geometry.Read(grid.Model)), "表格尺寸未改变");
        Escape(Viewport);
        Check(size.Matches(Geometry.Read(grid.Model)) && Page.SaveStatus == "已保存", "表格尺寸或坐标未恢复");
        StartDrag(MouseButton.Left, start);
        BeginCorner(grid, true, true, start);
        CompleteDrag(start - new Vector(22, 20));
        Check(!size.Matches(Geometry.Read(grid.Model)) && !GestureActive, "表格快速缩放未提交");
        Check(NavigateHistory(false) && size.Matches(Geometry.Read(grid.Model)), "快速缩放未恢复表格");
        SelectElement(grid);
        StartDrag(MouseButton.Left, start);
        DragTo(start + new Vector(24, 0));
        CompleteDrag(start + new Vector(48, 0));
        Check(Math.Abs(grid.Model.X - size.X - 48 / Camera.Matrix.M11) < 0.001, "表格移动遗漏最后一段位移");
        Check(NavigateHistory(false) && size.Matches(Geometry.Read(grid.Model)) && Page.SaveStatus == "已保存",
            "快速移动表格未一步恢复保存点");
        Console.WriteLine("PASS  松开位置补齐中键平移、图片与表格缩放、表格移动和单步撤销");
        SelectElement(null);
        Details.ClearConcept();
        Console.WriteLine("PASS  中键平移保留正文焦点、正文撤销、图片和表格缩放回滚");
        Console.WriteLine("PASS  连续放置取消、撤销重做、保存点、历史分支与关联线恢复");
    }

    internal void CheckHistoryScopes(MainWindow window, MainWindowViewModel vm, Action<Task> wait)
    {
        void Tick() => Dispatcher.Invoke(() => { }, System.Windows.Threading.DispatcherPriority.ApplicationIdle);
        var card = World.Children.OfType<ConceptNodeView>().Single();
        var a = card.Node;
        var original = a.Body;
        SelectElement(card);
        var text = Details.BodyEditor;
        Details.ShowSource();
        UpdateLayout();
        text.Focus();
        text.CaretIndex = text.Text.Length;
        var active = vm.TabManager.SelectedItem!;
        wait(vm.OpenPageAsync(Workspace.PageDefinition.Canvas, "焦点检查"));
        var other = vm.TabManager.SelectedItem!;
        Tick();
        wait(vm.Navigation.SelectTabAsync(active));
        Tick();
        Check(text.IsKeyboardFocused && text.CaretIndex == original.Length, "切回画布未恢复正文焦点或光标");
        window.Focus();
        foreach (var key in new[] { Key.Back, Key.Delete })
            window.RaiseEvent(new KeyEventArgs(Keyboard.PrimaryDevice, PresentationSource.FromVisual(this),
                Environment.TickCount, key) { RoutedEvent = Keyboard.PreviewKeyDownEvent });
        Check(Page.Elements.Contains(a) && Page.Edges.Count == 3, "外部焦点误删节点");
        var edge = Links.Children.OfType<CanvasEdgeView>().First();
        SelectElement(null);
        SelectEdge(edge);
        OpenRelation(edge.From, edge.To);
        string old = edge.Edge.Label;
        RelationText.Text = "未确认关系";
        RelationText.Select(1, 2);
        foreach (bool keep in new[] { true, false })
        {
            window.KeepRelationOnSwitch = keep;
            wait(vm.Navigation.SelectTabAsync(other));
            Tick();
            wait(vm.Navigation.SelectTabAsync(active));
            Tick();
            Check(RelationPanel.IsVisible == keep && edge.Edge.Label == old, "关系编辑切换行为错误");
            if (keep) Check(RelationText.IsKeyboardFocused && RelationText.Text == "未确认关系" &&
                RelationText.SelectedText == "确认", "返回关系编辑时输入或选区丢失");
        }
        window.KeepRelationOnSwitch = true;
        SelectElement(card);
        Details.ShowSource();
        text.Focus();
        text.AppendText("离开");
        wait(vm.Navigation.SelectTabAsync(other));
        wait(vm.Navigation.SelectTabAsync(active));
        Tick();
        text.AppendText("返回");
        Check(NavigateHistory(false, confirm: (_, n) => n == 1) && a.Body == original + "离开" &&
            NavigateHistory(false, confirm: (_, n) => n == 1) && a.Body == original, "切换标签未分组");
        wait(vm.Navigation.CloseTabAsync(other));
        Console.WriteLine("PASS  跨标签恢复正文与关系焦点、外部按键保护、关系编辑保留开关");

        Page.SaveTo(Page.FilePath);
        SelectElement(card);
        text.Focus();
        var camera = Camera.Matrix;
        var start = ViewCenter;
        void Write(string content)
        {
            text.Focus();
            Page.BreakTyping();
            text.AppendText(content);
        }
        Write("甲");
        foreach (bool clear in new[] { true, false })
        {
            window.ClearSelectionOnPan = clear;
            SelectElement(card);
            Viewport.Focus();
            BeginPan(MouseButton.Left, start);
            DragTo(start + new Vector(1, 0));
            CompleteDrag(start);
            Write("乙");
        }
        window.ClearSelectionOnPan = true;
        BeginPan(MouseButton.Left, start);
        CompleteDrag(start + new Vector(2, 0));
        Check(Camera.Matrix != camera, "快速平移被误判为单击");
        ApplyCamera(camera);
        Write("丙");
        BeginPan(MouseButton.Middle, start);
        DragTo(start + new Vector(8, 1));
        CompleteDrag(_last);
        ApplyCamera(camera);
        Write("丁");
        BeginPan(MouseButton.Left, start);
        DragTo(start + new Vector(8, 1));
        Check(CancelActiveGesture(), "取消平移失败");
        Write("戊");
        BeginPan(MouseButton.Left, start);
        CompleteDrag(start);
        Check(Page.UndoCount == 6, "空白单击产生额外记录");
        Write("己");
        Write("庚");
        Check(NavigateHistory(false, a) && NavigateHistory(false, a) && !NavigateHistory(false, a) &&
            a.Body == original + "甲乙乙丙丁戊", "正文撤销跨过空白单击边界");
        Check(NavigateHistory(true, a) && NavigateHistory(true) && a.Body.EndsWith("己庚") &&
            NavigateHistory(false, confirm: (_, n) => n == 2), "正文重做没有保留会话");
        window.StepwiseBodyUndo = true;
        Check(NavigateHistory(false) && a.Body.EndsWith("丁"), "画布逐步撤销无法跨组");
        window.StepwiseBodyUndo = false;
        Check(NavigateHistory(false, confirm: (_, n) => n == 5) && a.Body == original, "平移拆散了正文会话");
        Write("一");
        text.RaiseEvent(new KeyEventArgs(Keyboard.PrimaryDevice, PresentationSource.FromVisual(this),
            Environment.TickCount, Key.Escape) { RoutedEvent = Keyboard.PreviewKeyDownEvent });
        Write("二");
        SelectElement(World.Children.OfType<ImageElementView>().Single());
        Write("三");
        Check(NavigateHistory(false, confirm: (_, n) => n == 1) && a.Body == original + "一二" &&
            NavigateHistory(false, confirm: (_, n) => n == 1) && a.Body == original + "一" &&
            NavigateHistory(false, confirm: (_, n) => n == 1) && a.Body == original && Page.SaveStatus == "已保存",
            "Esc 或选择图片未结束会话");
        SelectElement(card);
        text.Focus();
        Console.WriteLine("PASS  正文会话区分单击、平移、取消、切换标签和同节点连续分组");
        text.AppendText("连");
        text.AppendText("续");
        Check(Page.UndoCount == 1 && NavigateHistory(false, a) && a.Body == original, "连续输入没有合并");
        text.SelectAll();
        text.SelectedText = "第一行\r\n🌊海";
        Page.BreakTyping();
        text.Select(text.Text.Length - 3, 2);
        text.SelectedText = "雾";
        Check(NavigateHistory(false, a) && text.Text == "第一行\r\n🌊海" &&
            NavigateHistory(false, a) && text.Text == original, "多行文本或代理对替换无法回退");
        text.AppendText("甲");
        Page.BreakTyping();
        text.AppendText("乙");
        Check(Page.UndoCount == 2 && ApplicationCommands.Undo.CanExecute(null, text), "正文步骤计数或命令不可用");
        ApplicationCommands.Undo.Execute(null, text);
        Check(text.Text == original + "甲" && text.IsKeyboardFocused, "局部撤销越界");
        ApplicationCommands.Redo.Execute(null, text);
        Check(text.Text == original + "甲乙", "局部重做错误");
        Viewport.Focus();
        CreateNode(ViewCenter);
        _editor!.Text = "乙节点";
        FinishEditing();
        var b = ((ConceptNodeView)_selected!).Node;
        SelectElement(card);
        text.AppendText("丙");
        SelectElement(World.Children.OfType<ConceptNodeView>().Single(c => c.Node == b));
        text.AppendText("丁");
        Page.BreakTyping();
        text.AppendText("戊");
        Check(Page.UndoCount == 6 && !NavigateHistory(false, a), "非栈顶节点可撤销");
        var bCard = (ConceptNodeView)_selected!;
        EditTitle(bCard);
        _editor!.Text = "改名后的乙";
        FinishEditing();
        Check(b.Name == "改名后的乙" && !Page.CanEditBody(b, false) && !NavigateHistory(false, b) &&
            b.Body == "丁戊", "同节点标题在栈顶时允许了正文撤销");
        Check(NavigateHistory(false) && b.Name == "乙节点" && Page.CanEditBody(b, false) &&
            !Page.CanEditBody(b, true) && !NavigateHistory(true, b), "正文越过重做栈顶的标题");
        SelectElement(bCard);
        Check(TryDeleteSelection() && !NavigateHistory(false, b) && NavigateHistory(false), "删除跨越正文边界");
        Check(NavigateHistory(false, b) && b.Body == "丁" && !NavigateHistory(true, a), "正文重做串节点");
        Check(NavigateHistory(true, b) && b.Body == "丁戊", "局部重做未恢复");
        window.StepwiseBodyUndo = true;
        bool UnexpectedPrompt(CanvasBlockItem node, int steps) => throw new InvalidOperationException("单步撤销弹出确认");
        Check(NavigateHistory(false, confirm: UnexpectedPrompt) && b.Body == "丁" && Page.UndoCount == 5,
            "画布单步撤销没有停在组内");
        Check(NavigateHistory(false, confirm: UnexpectedPrompt) && b.Body == "" && Page.UndoCount == 4 &&
            NavigateHistory(true) && b.Body == "丁戊", "逐步撤销改变了画布重做粒度");
        window.StepwiseBodyUndo = false;
        Console.WriteLine("PASS  画布逐步撤销正文免确认、保留整组重做、即时切回默认模式");
        Check(!NavigateHistory(false, confirm: (node, n) => false) && Page.UndoCount == 6, "取消确认仍修改历史");
        Check(NavigateHistory(false, confirm: (node, n) => node == b && n == 2) && b.Body == "" &&
            !NavigateHistory(false, b) && NavigateHistory(true, b) && b.Body == "丁", "整组撤销或分步重做错误");
        Check(NavigateHistory(true) && b.Body == "丁戊" && NavigateHistory(false, confirm: (_, _) => true),
            "剩余正文重做失败");
        Check(NavigateHistory(false, a) && !NavigateHistory(false, a) && a.Body == original + "甲乙",
            "越过新增节点撤销了上一段正文");
        Check(NavigateHistory(false) && !Page.Elements.Contains(b), "新增节点历史错位");
        Check(NavigateHistory(false, confirm: (_, n) => n == 2) && a.Body == original && Page.SaveStatus == "已保存",
            "未退回空栈");
        Check(NavigateHistory(true, a) && a.Body == original + "甲" && Page.UndoCount == 1,
            "保存前未停在正文组中间");
        int pending = Page.RedoCount;
        Page.SaveTo(Page.FilePath);
        Check(pending > 1 && Page.UndoCount == 0 && Page.RedoCount == pending &&
            !NavigateHistory(false, a) && Page.SaveStatus == "已保存", "保存没有只清空撤销栈");
        Check(NavigateHistory(true, a) && a.Body == original + "甲乙" && Page.SaveStatus == "未保存" &&
            !NavigateHistory(true, a), "保存后正文重做不能跨越新增节点");
        Check(NavigateHistory(true) && Page.Elements.Contains(b) && NavigateHistory(false) &&
            NavigateHistory(false, confirm: (_, n) => n == 1) && a.Body == original + "甲" &&
            Page.SaveStatus == "已保存", "撤销越过组内保存边界");
        SelectElement(card);
        text.Text = original;
        Check(Page.RedoCount == 0, "保存后提交修改没有截断重做");
        Page.SaveTo(Page.FilePath);
        Console.WriteLine("PASS  多节点分组、同节点标题阻断、栈顶约束及撤销确认");
        Console.WriteLine("PASS  组内保存保留重做、重新撤销到保存边界和新分支");

        SelectElement(card);
        for (int i = 0; i < 1001; i++) { Page.BreakTyping(); text.AppendText("字"); }
        Check(Page.UndoCount == 1000, "正文展开计数没有应用上限");
        Check(NavigateHistory(false, confirm: (_, n) => n == 1000) && a.Body == original + "字" &&
            Page.SaveStatus == "未保存", "超过上限后错误恢复保存标记");
        Check(Page.RedoCount == 1000, "连续撤销没有完整保留重做记录");
        Page.SaveTo(Page.FilePath);
        Check(Page.RedoCount == 1000 && Page.SaveStatus == "已保存" && NavigateHistory(true) &&
            Page.UndoCount == 1000 && Page.RedoCount == 0 && a.Body == original + new string('字', 1001) &&
            Page.SaveStatus == "未保存", "保存后满栈重做失败");
        Check(NavigateHistory(false, confirm: (_, n) => n == 1000) && Page.SaveStatus == "已保存" &&
            a.Body == original + "字", "保存未重置历史截断标志");
        text.Text = original;
        Check(Page.RedoCount == 0, "新编辑保留了过时的重做记录");
        Page.BreakTyping();
        text.AppendText("待重做");
        Check(NavigateHistory(false, a) && Page.RedoCount == 1, "失败保存前未建立重做记录");
        using (File.Open(Page.FilePath, FileMode.Open, FileAccess.Read, FileShare.None))
            try { Page.SaveTo(Page.FilePath); throw new InvalidOperationException("文件锁未阻止保存"); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { Check(Page.UndoCount == 1 && Page.RedoCount == 1 && Page.SaveStatus == "未保存", "失败保存清空历史"); }
        Page.SaveTo(Page.FilePath);
        Check(Page.UndoCount == 0 && Page.RedoCount == 1 && !NavigateHistory(false, a), "成功保存后历史错误");
        SelectElement(null);
        Details.ClearConcept();
        Viewport.Focus();
        Console.WriteLine("PASS  历史容量、截断保护、编辑分支、失败与成功保存");
    }

    internal void CheckEditingBoundaries(MainWindow window, MainWindowViewModel vm, Action<Task> wait)
    {
        void Tick() => Dispatcher.Invoke(() => { }, System.Windows.Threading.DispatcherPriority.ApplicationIdle);
        var node = World.Children.OfType<ConceptNodeView>().Single();
        var grid = World.Children.OfType<TableElementView>().Single();
        SelectElement(node);
        Details.ShowSource();
        SelectElement(grid);
        UpdateLayout();
        string cell = grid.Model.Cells[1][1];
        grid.Pick(1, 1, true);
        var editor = grid.Editor!;
        UpdateLayout();
        editor.Focus();
        editor.CaretIndex = editor.Text.Length;
        System.Windows.Documents.EditingCommands.Backspace.Execute(null, editor);
        Check(editor.CanUndo && grid.Model.Cells[1][1] == cell && Page.UndoCount == 0, "单元格输入提前提交");
        editor.Undo();
        grid.CommitCell();
        Check(Page.SaveStatus == "已保存" && Page.UndoCount == 0, "单元格还原后留下历史");
        grid.Pick(1, 1, true);
        grid.Editor!.Text = "临时";
        grid.Editor.Text = "新地点";
        var body = Details.BodyEditor;
        body.Focus();
        Check(body.IsKeyboardFocused && grid.Editor == null && Page.UndoCount == 1 &&
            grid.Model.Cells[1][1] == "新地点", "离开单元格未提交一次修改");
        var original = body.Text;
        body.AppendText("正文");
        void CheckDuringPan(RoutedCommand command, bool redo)
        {
            Check(command.CanExecute(null, body), "平移前正文命令不可用");
            var state = (body.Text, Page.UndoCount, Page.RedoCount);
            BeginPan(MouseButton.Middle, ViewCenter);
            Check(GestureActive && body.IsKeyboardFocused, "平移时未保留正文焦点");
            Check(!command.CanExecute(null, body) && !NavigateHistory(redo, node.Node),
                "平移期间正文命令的可用状态或执行结果错误");
            Check(CancelActiveGesture() && command.CanExecute(null, body) &&
                state == (body.Text, Page.UndoCount, Page.RedoCount), "取消平移改变了正文历史");
        }
        CheckDuringPan(ApplicationCommands.Undo, false);
        ApplicationCommands.Undo.Execute(null, body);
        CheckDuringPan(ApplicationCommands.Redo, true);
        Console.WriteLine("PASS  中键平移期间禁用正文撤销与重做，取消后恢复");
        Check(body.Text == original && Page.UndoCount == 1 && body.IsKeyboardFocused, "表格阻断了正文撤销");
        Viewport.Focus();
        string? observedStatus = null;
        void ObserveHistory() => observedStatus = Page.SaveStatus;
        Page.HistoryChanged += ObserveHistory;
        try
        {
            Check(NavigateHistory(false) && grid.Model.Cells[1][1] == cell && Page.SaveStatus == "已保存",
                "画布未整步恢复单元格");
            Check(observedStatus == Page.SaveStatus, "历史通知读取到过时的保存状态");
        }
        finally { Page.HistoryChanged -= ObserveHistory; }
        Console.WriteLine("PASS  单元格本地撤销、失焦一次提交、跨区域正文撤销与单元格还原");
        SelectElement(node);
        double x = node.Node.X;
        var oldFile = File.ReadAllBytes(Page.FilePath);
        StartDrag(MouseButton.Left, ViewCenter);
        DragTo(ViewCenter + new Vector(50, 0));
        Check(GestureActive && node.Node.X != x && !ApplicationCommands.Save.CanExecute(null, window),
            "拖动中允许执行保存");
        try { Page.SaveTo(Page.FilePath); throw new Exception("控制器未阻止拖动中保存"); }
        catch (InvalidOperationException) { }
        Check(oldFile.SequenceEqual(File.ReadAllBytes(Page.FilePath)) && CancelActiveGesture() &&
            node.Node.X == x && ApplicationCommands.Save.CanExecute(null, window), "保存打断拖动或无法回滚");
        Console.WriteLine("PASS  拖动中禁止保存，Esc 仍能恢复且磁盘未被覆盖");
        window.HistoryButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Tick();
        Check(window.History.IsVisible && window.HistoryButton.IsEnabled, "未打开历史面板");
        for (int i = 0; i < 6; i++)
        {
            Page.BreakTyping();
            body.AppendText(i.ToString());
        }
        for (int i = 0; i < 3; i++) Check(NavigateHistory(false, node.Node), "局部撤销失败");
        window.SetHistoryCapacity(2);
        Tick();
        Check(Page.UndoCount == 2 && Page.RedoCount == 2 && window.History.UndoRows.Items.Count == 2 &&
            window.History.RedoMeter.Text == "2 / 2" && window.History.UndoMeter.Text == "2 / 2", "历史未独立限制");
        Check(window.History.UndoRows.Items[0].ToString()!.Contains("「2」") &&
            window.History.RedoRows.Items[0].ToString()!.Contains("「3」"), "历史顺序或改动预览错误");
        if (Environment.GetEnvironmentVariable("CC_HISTORY") is string path)
        {
            var bitmap = new RenderTargetBitmap((int)window.History.ActualWidth, (int)window.History.ActualHeight,
                96, 96, System.Windows.Media.PixelFormats.Pbgra32);
            bitmap.Render((FrameworkElement)window.History.Content);
            var png = new PngBitmapEncoder();
            png.Frames.Add(BitmapFrame.Create(bitmap));
            using var output = File.Create(path);
            png.Save(output);
        }
        var tab = vm.TabManager.SelectedItem!;
        wait(vm.OpenPageAsync(Workspace.PageDefinition.Canvas, "历史检查"));
        var other = vm.TabManager.SelectedItem!;
        Tick();
        Check(window.History.UndoMeter.Text == "0 / 2" && window.History.RedoRows.Items.Count == 0, "历史面板串页");
        wait(vm.Navigation.SelectTabAsync(tab));
        Tick();
        wait(vm.Navigation.CloseTabAsync(other));
        Tick();
        Check(window.History.UndoRows.Items.Count == 2 && Page.RedoCount == 2, "返回画布后历史丢失");
        SelectElement(grid);
        var camera = Camera.Matrix;
        Check(NavigateHistory(true) && body.Text == original + "01234" && Page.UndoCount == 2 &&
            HistoryEdges.Children.Count == 1 && _selected == grid && camera == Camera.Matrix,
            "历史虚线、重做方向或选择状态错误");
        Check(NavigateHistory(false, confirm: (_, n) => n == 2) && Page.SaveStatus == "未保存" &&
            body.Text == original + "012", "截断历史后错误恢复保存状态");
        window.SetHistoryCapacity(1000);
        window.HistoryButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        body.Text = original;
        Page.SaveTo(Page.FilePath);
        SelectElement(null);
        Details.ClearConcept();
        Viewport.Focus();
        Console.WriteLine("PASS  历史面板、跨标签隔离、两个栈各自满容量、虚线反馈与选择保留");
    }

    internal void CheckCellClipboard()
    {
        TableElementView Pick()
        {
            var card = World.Children.OfType<TableElementView>().Single();
            SelectElement(card);
            card.Pick(0, 0, false);
            return card;
        }
        const string literal = "白塔\r\n\"渡口\"\t备注";
        var data = CanvasClipboard.CellData(literal);
        Check(CanvasClipboard.ReadText(data, out var value, out bool single) && single && value == literal,
            "单元格复制丢失原文或标记");
        var card = Pick();
        PasteCells(card, value, single);
        Check(card.Model.Cells[0][0] == literal && card.Model.Cells[1][0] == "钥匙" &&
            card.Model.Cells[0][1] == "去向" && NavigateHistory(false), "单元格粘贴覆盖邻格");
        card = Pick();
        PasteCells(card, "物件", true);
        var external = new DataObject();
        external.SetText("物件\t去向\n钥匙\t钟楼");
        Check(CanvasClipboard.ReadText(external, out value, out single) && !single, "外部复制沿用了单格标记");
        PasteCells(card, value, single);
        Check(Page.UndoCount == 0 && Page.RedoCount == 1 && Page.SaveStatus == "已保存" &&
            NavigateHistory(true) && Pick().Model.Cells[0][0] == literal && NavigateHistory(false),
            "原样粘贴破坏保存点或重做");
        SelectElement(null);
        Viewport.Focus();
        Console.WriteLine("PASS  单格原文、外部二维文本、原样粘贴保留重做");
    }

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
        void Arrow() => ToolArrow.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        void SwitchMode() => PlacementMode.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Check(!IsPlacing && !ToolChoices.IsVisible && _placement == Placement.Once, "初始添加状态错误");
        Arrow();
        var originalIcon = CurrentIcon.Data;
        PictureTool.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Check(!IsPlacing && _tool == ElementType.Image && CurrentIcon.Data != originalIcon && ToolChoices.IsVisible,
            "仅切换图片类型时进入添加状态");
        SwitchMode();
        Check(!IsPlacing && _placement == Placement.Continuous && PlacementLabel.Text == "连续", "切换模式激活工具");
        ClickTool();
        TableTool.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Check(IsPlacing && _tool == ElementType.Table && ToolChoices.IsVisible, "选中后换类型改变了添加状态");
        Arrow();
        Check(IsPlacing && !ToolChoices.IsVisible && _placement == Placement.Continuous, "收起选项退出放置");
        Viewport.RaiseEvent(new MouseButtonEventArgs(Mouse.PrimaryDevice, Environment.TickCount, MouseButton.Right)
            { RoutedEvent = Mouse.PreviewMouseDownEvent });
        Check(!IsPlacing && _placement == Placement.Continuous, "收起选项后右键不能退出或改变了模式");
        ClickTool();
        ClickTool();
        Check(!IsPlacing && _placement == Placement.Continuous, "连续点击主按钮改变放置模式");
        ClickTool();
        Check(IsPlacing && !ToolChoices.IsVisible && _placement == Placement.Continuous, "主按钮改变模式或展开状态");
        KeyPress(Key.Escape);
        Check(!IsPlacing && !ToolChoices.IsVisible && Page.Elements.Count == initial, "收起后取消放置失败");
        Arrow();
        SwitchMode();
        ClickTool();
        var drop = ViewCenter + new Vector(35, 15);
        PlaceTool(drop);
        UpdateLayout();
        Check(!IsPlacing && ToolChoices.IsVisible && Table != null && (Camera.Transform(Table.Center) - drop).Length < 2,
            "表格未按落点放置");
        Check(TryDeleteSelection(), "放置后的测试表格无法删除");
        ClickTool();
        SwitchMode();
        Check(IsPlacing && _placement == Placement.Continuous, "模式切换改变选中状态");
        PlaceTool(drop);
        Check(IsPlacing && TryDeleteSelection(), "首次连续放置后工具退出");
        PlaceTool(drop);
        Check(IsPlacing && TryDeleteSelection(), "无法连续放置表格");
        KeyPress(Key.Escape);
        Check(!IsPlacing && !ToolChoices.IsVisible && _placement == Placement.Continuous, "Esc 未退出连续放置");
        Arrow();
        SwitchMode();
        ClickTool();
        ConceptTool.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Viewport.RaiseEvent(new MouseButtonEventArgs(Mouse.PrimaryDevice, Environment.TickCount, MouseButton.Left)
            { RoutedEvent = Mouse.PreviewMouseDownEvent });
        CommitTitle();
        Check(!IsPlacing && Details.CurrentConcept != null, "未恢复单次放置");
        Check(TryDeleteSelection() && Details.CurrentConcept == null, "删除概念后仍可编辑其正文");
        Console.WriteLine("PASS  单次与连续放置、删除当前概念清空正文");
        Console.WriteLine("PASS  添加按钮独立切换选中、展开、类型与放置模式");
        Arrow();
        ClickTool();
        TableTool.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Arrow();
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
        CanvasClipboard.CopyTable(data);
        var copy = CanvasClipboard.TableCopy()!;
        copy.Cells[1][0] = "副本";
        copy.ColumnWidths[0] = 50;
        Check(copy.Id != data.Id && data.Cells[1][0] == "白塔" && data.ColumnWidths[0] == 112 &&
            CanvasClipboard.TableCopy()!.Cells[1][0] == "白塔", "表格副本共享数组");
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

    internal void CheckRelationOverlay(MainWindow window)
    {
        var items = World.Children.OfType<CanvasElementView>().Take(2).ToArray();
        OpenRelation(items[0], items[1]);
        window.UpdateLayout();
        var rect = ApplyRelation.TransformToAncestor(window.WorkspaceOverlay)
            .TransformBounds(new Rect(ApplyRelation.RenderSize));
        Check(ApplyRelation.IsVisible && rect.Width > 0 &&
            new Rect(window.WorkspaceOverlay.RenderSize).Contains(rect), "窄画布确认按钮被挡住");
        CloseRelation();
    }

    private static void CheckEdgeClearance()
    {
        var tall = new ImageElementView(new CanvasImage { X = -50, Y = -110, Width = 100, Height = 220 });
        void Arrange(CanvasElementView item)
        {
            item.Measure(new System.Windows.Size(double.PositiveInfinity, double.PositiveInfinity));
            item.Arrange(new Rect(item.DesiredSize));
        }
        Arrange(tall);
        foreach (var other in new CanvasElementView[]
        {
            new ImageElementView(new CanvasImage { X = -30, Y = 165, Width = 60, Height = 60 }),
            new ConceptNodeView(new CanvasBlockItem { X = -70, Y = 165, Name = "人物" }),
            new TableElementView(new CanvasTable { X = -55, Y = 116, ColumnWidths = [86],
                RowHeights = [36], Cells = [["资料"]] })
        })
        {
            Arrange(other);
            foreach (double offset in new double[] { -38, 0, 38 })
            foreach (var (from, to) in new[] { (other, (CanvasElementView)tall), (tall, other) })
            {
                var link = new CanvasEdgeView(new CanvasEdge(from.Element, to.Element, "关联"), from, to);
                link.Draw(offset);
                var arrow = (System.Windows.Shapes.Polygon)link.Children[2];
                foreach (var bounds in new[] { from.Bounds, to.Bounds })
                    Check(!bounds.IntersectsWith(link.LabelBounds(link.LabelCenter)) && !arrow.Points.Any(p => bounds.Contains(p)),
                        "长图端点遮挡箭头或文字");
            }
        }
        Console.WriteLine("PASS  长图与图片、概念、近距离表格间双向连线的文字和箭头避让");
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
        CheckEdgeClearance();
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
        Check(!DetailsVisible, "概念按下时过早展开右栏");
        Viewport.RaiseEvent(new MouseButtonEventArgs(Mouse.PrimaryDevice, Environment.TickCount, MouseButton.Left)
            { RoutedEvent = Mouse.MouseUpEvent });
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
            ShowChoices(true);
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
        window.UpdateLayout();
        Check(window.WorkspaceOverlay.Child == RelationPanel && RelationPanel.ActualWidth >= 376 &&
            ApplyRelation.TranslatePoint(new Point(), RelationPanel).X + ApplyRelation.ActualWidth <= RelationPanel.ActualWidth,
            "关系确认按钮被裁切");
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
