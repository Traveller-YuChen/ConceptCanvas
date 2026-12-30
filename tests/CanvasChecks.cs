using System.Windows.Input;
using System.Windows.Controls;
using System.IO;
using System.Windows;
using System.Windows.Threading;
using ConceptCanvas.CanvasEditor;
using ConceptCanvas.Dialogs;
using ConceptCanvas.Shell;
using ConceptCanvas.Workspace;

internal static class CanvasChecks
{
    [STAThread]
    static int Main()
    {
        using var timeout = new System.Threading.Timer(_ => {
            Console.Error.WriteLine("FAIL: timeout");
            Environment.Exit(2);
        }, null, TimeSpan.FromSeconds(90), Timeout.InfiniteTimeSpan);
        try
        {
            Environment.SetEnvironmentVariable("CONCEPTCANVAS_RESOURCES", Path.GetFullPath("测试资源库"));
            var app = new ConceptCanvas.App { InstanceName = @"Local\ConceptCanvas.Test." + Guid.NewGuid() };
            app.InitializeComponent();
            app.ShutdownMode = ShutdownMode.OnExplicitShutdown;
            app.Startup += (_, _) => app.Dispatcher.BeginInvoke(DispatcherPriority.Loaded,
                new Action(() => app.MainWindow.Opacity = 0));
            app.Dispatcher.Invoke(() => {}, DispatcherPriority.ApplicationIdle);
            var window = (MainWindow)app.MainWindow;
            window.UpdateLayout();
            bool another = ConceptCanvas.App.EnterSession(app.InstanceName, out var duplicate);
            duplicate?.Dispose();
#if DEBUG
            Require(another, "Debug 未允许多开");
            Console.WriteLine("PASS  Debug 允许多开");
#else
            Require(!another, "Release 允许重复启动");
            Console.WriteLine("PASS  Release 拒绝同一会话的第二个实例");
#endif
            var vm = (MainWindowViewModel)window.DataContext;
            vm.OpenPageAsync(PageDefinition.Canvas, "测试画布").GetAwaiter().GetResult();
            window.Dispatcher.Invoke(() => {}, DispatcherPriority.ApplicationIdle);
            var page = (CanvasPageController)((CanvasPageView)vm.CurrentPage!).DataContext;
            string path = Path.GetFullPath("雾港.ccanvas");
            CheckStorage(page, path);
            CheckCancel(app, window, vm, page, path);
            SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext());
            CheckFolders(window, vm, page, path);
            return 0;
        }
        catch (Exception error)
        {
            Console.Error.WriteLine(error);
            return 1;
        }
    }

    static void Require(bool ok, string message)
    {
        if (!ok) throw new InvalidOperationException(message);
    }

    static void CheckStorage(CanvasPageController page, string path)
    {
        var tower = page.Add(-150, 25);
        var guild = page.Add(120, -50);
        var person = page.Add(0, 80);
        tower.Name = guild.Name = "白塔";
        tower.Body = "旧港\r\n灯塔";
        guild.Body = "商会";
        person.Name = "沈岚";
        page.Connect(person, guild, "曾任会长");
        page.Connect(guild, tower, "管理");
        page.Connect(person, tower, "居住");
        page.CameraState = (21, -32, 1.5);
        page.SaveTo(path);

        var saved = CanvasFile.Read(path);
        var original = page.Nodes.Select(n => (n.Id, n.Name, n.Body, n.X, n.Y));
        Require(saved.Nodes.Count == 3 && original.SequenceEqual(
            saved.Nodes.Select(n => (n.Id, n.Name, n.Body, n.X, n.Y))), "同名节点或正文错位");
        Require((saved.X, saved.Y, saved.Zoom) == page.CameraState, "视角变化");
        Require(saved.Edges.Count == 3 && saved.Edges.Any(e => e.From.Id == person.Id &&
            e.To.Id == guild.Id && e.Label == "曾任会长"), "关系方向或内容错误");
        Console.WriteLine("PASS 1/17  保存并读回同名节点、正文、位置、关系与视角");

        page.RemoveSelection([guild], []);
        Require(page.SaveStatus == "未保存" && page.Nodes.Count() == 2 && page.Edges.Count == 1,
            "删除后状态错误");
        page.SaveTo(path);
        var after = CanvasFile.Read(path);
        var edge = after.Edges.Single();
        Require(after.Nodes.Count == 2 && after.Nodes.All(n => n.Id != guild.Id) &&
            edge.From.Id == person.Id && edge.To.Id == tower.Id && edge.Label == "居住",
            "关联线残留或无关线丢失");
        Console.WriteLine("PASS 2/17  删除节点清理入边和出边，保留其他关系");

        var before = File.ReadAllBytes(path);
        person.Body = "尚未保存的内容";
        page.MarkChanged();
        using (File.Open(path, FileMode.Open, FileAccess.Read, FileShare.Read))
        {
            try { page.SaveTo(path); throw new InvalidOperationException("锁定时写入成功"); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        }
        Require(page.SaveStatus == "未保存" && before.SequenceEqual(File.ReadAllBytes(path)),
            "保存失败导致原文件或状态改变");
        Console.WriteLine("PASS 3/17  保存失败保留旧文件与未保存标记");
    }

    static void CheckCancel(ConceptCanvas.App app, MainWindow window, MainWindowViewModel vm,
        CanvasPageController page, string path)
    {
        var view = vm.CurrentPage;
        var before = File.ReadAllBytes(path);
        bool prompted = false;
        // 在确认窗口的消息循环中关闭对话框，模拟取消退出。
        window.Dispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle, new Action(() => {
            var dialog = app.Windows.OfType<UnsavedChangesWindow>().SingleOrDefault();
            if (dialog == null) return;
            prompted = true;
            dialog.Close();
        }));
        window.Close();
        Require(view is CanvasPageView canvas && canvas.DataContext == page && prompted && window.IsVisible && vm.CurrentPage == view && page.SaveStatus == "未保存"
            && page.Nodes.Any(n => n.Body == "尚未保存的内容")
            && before.SequenceEqual(File.ReadAllBytes(path)), "取消退出未保留修改");
        Console.WriteLine("PASS 4/17  取消退出保留当前页面与修改，磁盘内容不变");
    }
    static void CheckFolders(MainWindow w, MainWindowViewModel vm, CanvasPageController page, string path)
    {
        void Tick() => w.Dispatcher.Invoke(() => { }, DispatcherPriority.ApplicationIdle);
        void Wait(Task task)
        {
            while (!task.IsCompleted) { Tick(); Thread.Sleep(1); }
            task.GetAwaiter().GetResult();
            Tick();
            w.UpdateLayout();
        }
        void Enter(TreeViewItem row)
        {
            row.IsSelected = true;
            row.RaiseEvent(new KeyEventArgs(Keyboard.PrimaryDevice, PresentationSource.FromVisual(w),
                Environment.TickCount, Key.Enter) { RoutedEvent = Keyboard.PreviewKeyDownEvent });
            Tick();
        }

        ResourceChecks.Run(w, vm, Wait);
        ElementChecks.Run(w, vm, Wait);
        string root = Directory.CreateDirectory("雾港设定集").FullName;
        string a = Directory.CreateDirectory(Path.Combine(root, "人物")).FullName;
        string b = Directory.CreateDirectory(Path.Combine(root, "势力")).FullName;
        string first = Path.Combine(a, "白塔.md"), second = Path.Combine(b, "白塔.md");
        File.WriteAllText(first, "灯塔");
        File.WriteAllText(second, "商会");
        File.WriteAllText(Path.Combine(root, "素材.png"), "");
        File.WriteAllText(Path.Combine(root, "故事年表.txt"), "初冬，商船入港。");
        string chart = Path.Combine(root, "旧港关系图.ccanvas");
        var port = new CanvasBlockItem { Name = "旧港", X = -145, Y = 62 };
        var captain = new CanvasBlockItem { Name = "沈岚", X = 0, Y = -80 };
        var guild = new CanvasBlockItem { Name = "渡口商会", X = 145, Y = 62 };
        CanvasFile.Write(chart, [port, captain, guild],
            [new CanvasEdge(captain, guild, "曾任会长"), new CanvasEdge(guild, port, "驻地"),
             new CanvasEdge(captain, port, "居住")], 0, 0, 1);
        Wait(w.ReadFolderAsync(root));
        var tree = w.FolderTree;
        Require(tree.Items.Count == 4 && w.FolderPanel.IsVisible, "目录过滤错误");
        w.ProjectButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Require(!w.FolderPanel.IsVisible, "项目按钮未收起文件树");
        w.ProjectButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Require(w.FolderPanel.IsVisible && tree.Items.Count == 4, "项目按钮未还原文件树");
        var people = tree.Items.Cast<TreeViewItem>().Single(i => Equals(i.ToolTip, a));
        Enter(people);
        while (people.Items.Count == 0 || ((TreeViewItem)people.Items[0]).Tag == null) Tick();
        var note = (TreeViewItem)people.Items[0];
        Require(Equals(note.ToolTip, first), "展开子目录错误");
        int count = vm.TabManager.Tabs.Count;
        note.RaiseEvent(new MouseButtonEventArgs(Mouse.PrimaryDevice, Environment.TickCount, MouseButton.Left)
            { RoutedEvent = Control.MouseDoubleClickEvent });
        while (vm.TabManager.Tabs.Count == count) Tick();
        Wait(Task.WhenAll(vm.OpenLocalFileAsync(first), vm.OpenLocalFileAsync(first.ToUpperInvariant())));
        Require(vm.TabManager.Tabs.Count == count + 1, "文本重复打开");
        var tab = vm.TabManager.SelectedItem!;
        vm.PageManager.TryGetController(tab.PageId, out var controller);
        var text = (ConceptCanvas.TextEditor.TextPageController)controller!;
        ((ConceptCanvas.TextEditor.TextPageView)vm.CurrentPage!).Editor.AppendText("旧址");
        Wait(vm.OpenLocalFileAsync(second));
        Require(vm.TabManager.Tabs.Count == count + 2 && vm.TabManager.SelectedItem != tab, "同名文件被合并");
        Wait(vm.OpenLocalFileAsync(first));
        Require(vm.TabManager.SelectedItem == tab && text.Content == "灯塔旧址", "未保存的文本丢失");
        Console.WriteLine("PASS 5/17  子目录、扩展名过滤、同名文本与重复打开");
        Require(tree.SelectedItem == note, "目录没有跟随当前标签");
        var graph = tree.Items.Cast<TreeViewItem>().Single(i => Equals(i.ToolTip, chart));
        Enter(graph);
        while (vm.TabManager.Tabs.Count < count + 3) Tick();
        Wait(vm.OpenLocalFileAsync(chart));
        Require(vm.TabManager.Tabs.Count == count + 3 && vm.CurrentPage is CanvasPageView, "画布未复用");
        w.UpdateLayout();
        void Blocked(Action change)
        {
            try { change(); }
            catch (IOException) { return; }
            throw new Exception("未拦截冲突操作");
        }
        Blocked(() => w.ChangeEntry(first, false, b, "白塔.md", "移动"));
        Blocked(() => w.ChangeEntry(a, true, root, "人物", "删除"));
        Blocked(() => w.CheckTarget(a, true, a, "循环"));
        Require(text.FilePath == first && File.ReadAllText(second) == "商会", "冲突后路径或内容变化");
        string moved = Path.Combine(root, "新人物");
        w.ChangeEntry(a, true, root, "新人物", "移动");
        Require(text.FilePath == Path.Combine(moved, "白塔.md") && text.Content == "灯塔旧址", "后台页未同步");
        w.ChangeEntry(moved, true, root, "人物", "移动");
        w.ChangeEntry(chart, false, a, "新图.ccanvas", "移动");
        string chartCopy = Path.Combine(a, "新图.ccanvas");
        Require(vm.FindCanvas(chartCopy)?.Title == "新图" && vm.FindCanvas(chart) == null, "画布未同步");
        w.ChangeEntry(chartCopy, false, root, Path.GetFileName(chart), "移动");
        string clone = w.CheckTarget(a, true, b, "副本");
        MainWindow.CopyEntry(a, clone, true);
        Require(File.ReadAllText(Path.Combine(clone, "白塔.md")) == "灯塔", "复制版本错误");
        w.ChangeEntry(clone, true, root, "副本", "删除");
        string recycled = Path.Combine(root, ".概念画布回收站", "副本");
        w.ChangeEntry(recycled, true, b, "副本", "移动");
        Require(File.Exists(Path.Combine(clone, "白塔.md")), "恢复失败");
        Directory.Delete(clone, true);
        Directory.Delete(Path.GetDirectoryName(recycled)!);
        Console.WriteLine("PASS  文件冲突、后台文本、画布移动、复制与恢复");
        void Snapshot(string output)
        {
            var visual = (FrameworkElement)w.Content;
            var bitmap = new System.Windows.Media.Imaging.RenderTargetBitmap((int)visual.ActualWidth,
                (int)visual.ActualHeight, 96, 96, System.Windows.Media.PixelFormats.Pbgra32);
            bitmap.Render(visual);
            var png = new System.Windows.Media.Imaging.PngBitmapEncoder();
            png.Frames.Add(System.Windows.Media.Imaging.BitmapFrame.Create(bitmap));
            using var stream = File.Create(output);
            png.Save(stream);
        }
        if (Environment.GetEnvironmentVariable("CC_PREVIEW") is string output) Snapshot(output);
        var view = (CanvasPageView)vm.CurrentPage!;
        var model = (CanvasPageController)view.DataContext;
        model.Nodes.Single(n => n.Name == "沈岚").Body = "三年前离开渡口商会，仍替旧友传信。";
        model.MarkChanged();
        File.WriteAllText(Path.Combine(root, "故事年表.txt"), "初冬\n沈岚离开商会。\r\n次年春，旧港重开。");
        MainWindow.Hit[] Find(string term)
        {
            w.Query.Text = term;
            Wait(w.SearchAsync());
            return w.Matches.Items.Cast<MainWindow.Hit>().ToArray();
        }
        var found = Find("商会");
        Require(found.Length == 4 && found.Any(h => h.Path == second), "跨目录搜索结果不完整");
        Wait(w.JumpAsync(found.Single(h => h.Node == captain.Id)));
        Require(view.Details.TitleLabel.Text == "沈岚" && view.Details.BodyEditor.SelectedText == "商会"
            && model.SaveStatus == "未保存", "正文定位失败");
        if (Environment.GetEnvironmentVariable("CC_SEARCH") is string createPreview) Snapshot(createPreview);
        var details = view.Details;
        var body = details.BodyEditor;
        string previousBody = body.Text;
        body.SelectAll();
        body.SelectedText = "## 守塔人\r\n**沈岚** · 渡口商会前任会长\r\n\r\n> 雾起之前，记得点灯。\r\n\r\n### 随身物件\r\n- 一把铜钥匙\r\n- 一封没有署名的信";
        string markdownBody = body.Text;
        body.Select(3, 3);
        Click(details.Mode);
        Tick();
        w.UpdateLayout();
        string ReadBody()
        {
            var doc = details.Reader.Document!;
            return new System.Windows.Documents.TextRange(doc.ContentStart, doc.ContentEnd).Text;
        }
        Require(details.Reader.IsVisible && !body.IsVisible && ReadBody().Contains("守塔人") &&
            !ReadBody().Contains("**") && model.SaveStatus == "未保存", "节点未显示最新正文");
        if (Environment.GetEnvironmentVariable("CC_NODE") is string nodeImage) Snapshot(nodeImage);
        void Resize(System.Windows.Controls.Primitives.Thumb grip, double delta)
        {
            grip.RaiseEvent(new System.Windows.Controls.Primitives.DragDeltaEventArgs(delta, 0)
                { RoutedEvent = System.Windows.Controls.Primitives.Thumb.DragDeltaEvent });
            Tick();
            w.UpdateLayout();
        }
        var origin = view.World.TranslatePoint(new System.Windows.Point(), w);
        var coordinates = view.Coordinates.Text;
        var selection = view.CountLabel.Text;
        void CheckFrame()
        {
            Tick();
            w.UpdateLayout();
            Require((view.World.TranslatePoint(new System.Windows.Point(), w) - origin).Length < .01 &&
                view.Coordinates.Text == coordinates, "侧栏开合移动了画布或视角坐标");
            Require(w.StatusBarHost.Child == view.PageStatus &&
                Math.Abs(w.StatusBarHost.ActualWidth - ((FrameworkElement)w.Content).ActualWidth) < 1 &&
                view.CountLabel.Text == selection, "底栏宽度或选择状态变化");
        }
        Click(w.ProjectButton);
        CheckFrame();
        Click(w.ProjectButton);
        CheckFrame();
        Click(w.CloseRightButton);
        CheckFrame();
        w.RequestDetails(view);
        CheckFrame();
        Console.WriteLine("PASS  两侧栏开合保持屏幕位置、坐标与全宽底栏");
        double originalRight = w.RightRail.ActualWidth;
        Resize(w.RightGrip, originalRight - 200);
        CheckFrame();
        Require(Math.Abs(w.RightRail.ActualWidth - 200) < 2, "右侧分隔线未调整宽度");
        if (Environment.GetEnvironmentVariable("CC_NODE_NARROW") is string narrowNode) Snapshot(narrowNode);
        Resize(w.RightGrip, 200 - originalRight);
        double originalLeft = w.LeftRail.ActualWidth;
        Resize(w.LeftGrip, 35);
        CheckFrame();
        Require(w.LeftRail.ActualWidth > originalLeft && w.CurrentPageHost.ActualWidth >= 240, "左侧分隔线无效");
        Click(w.LibraryButton);
        Tick();
        Require(w.LeftLibrary.IsVisible && !w.FolderPanel.IsVisible, "资源未切换到左侧");
        Click(w.ProjectButton);
        Tick();
        Require(w.FolderPanel.IsVisible && !w.LeftLibrary.IsVisible && w.Query.Text == "商会" &&
            Math.Abs(w.LeftRail.ActualWidth - originalLeft - 35) < 2, "切换工具丢失宽度或查询");
        Resize(w.LeftGrip, -35);
        Wait(w.MoveResourceAsync(MainWindow.HostPosition.Right));
        Require(w.RightHost.IsVisible && !details.IsVisible && w.DetailsTab.IsVisible, "资源与详情未共用右栏");
        w.RequestDetails(view, automatic: true);
        Require(w.RightHost.IsVisible, "自动切换默认值错误");
        var options = new SettingsWindow(w.MainTabStrip) { Owner = w, Opacity = 0 };
        options.Show();
        options.Sections.SelectedIndex = 2;
        Tick();
        Require(options.WorkspaceOptions.IsVisible && options.ExpandOption.IsChecked == true &&
            options.FollowOption.IsChecked == false, "工作区设置初始值错误");
        Require(options.DragThresholdOption.IsChecked == true && options.ClearPanOption.IsChecked == true, "拖动默认设置错误");
        Require(options.KeepRelationOption.IsChecked == true, "关系编辑默认未保留");
        Require(options.StepwiseBodyUndoOption.IsChecked == false && !w.StepwiseBodyUndo &&
            options.StepwiseBodyUndoOption.TranslatePoint(new System.Windows.Point(0, options.StepwiseBodyUndoOption.ActualHeight), options).Y
                <= options.ActualHeight, "逐步撤销默认值错误或设置项被遮挡");
        Require(options.CapacityInput.Text == "1000", "历史默认容量错误");
        options.CapacityInput.Text = "0";
        Click(options.ApplyHistoryCapacity);
        Require(model.HistoryCapacity == 1000, "接受无效容量");
        options.CapacityInput.Text = "1200";
        Click(options.ApplyHistoryCapacity);
        Require(model.HistoryCapacity == 1200 && w.HistoryCapacity == 1200, "历史容量没有生效");
        options.CapacityInput.Text = "1000";
        Click(options.ApplyHistoryCapacity);
        options.StepwiseBodyUndoOption.IsChecked = true;
        options.KeepRelationOption.IsChecked = false;
        Require(options.DragDetailsOption.IsChecked == false, "拖动显示详情应默认关闭");
        options.DragDetailsOption.IsChecked = true;
        options.DragThresholdOption.IsChecked = options.ClearPanOption.IsChecked = false;
        Tick();
        Require(!w.KeepRelationOnSwitch && !w.UseDragThreshold && !w.ClearSelectionOnPan, "拖动设置未生效");
        Require(w.ShowDetailsOnDrag, "拖动显示详情开关未生效");
        options.DragDetailsOption.IsChecked = false;
        Require(w.StepwiseBodyUndo, "未启用画布逐步撤销");
        options.StepwiseBodyUndoOption.IsChecked = false;
        options.KeepRelationOption.IsChecked = true;
        options.DragThresholdOption.IsChecked = options.ClearPanOption.IsChecked = true;
        options.FollowOption.IsChecked = true;
        Tick();
        Require(!w.StepwiseBodyUndo, "未恢复画布整组撤销");
        Require(w.FollowConcept, "设置面板未更新详情跟随选项");
        options.FollowOption.IsChecked = false;
        options.ExpandOption.IsChecked = false;
        Tick();
        Require(!w.FollowConcept && !w.ExpandDetails, "工作区设置未即时生效");
        options.Sections.SelectedIndex = 3;
        Tick();
        Require(options.Independent.IsVisible && options.LibraryPath.IsVisible && !options.WorkspaceOptions.IsVisible,
            "资源设置未独立归类");
        Require(options.WarnCrossLibraryCut.IsChecked == true && !options.ReferenceDisplay.IsEnabled &&
            options.ReferenceDisplay.SelectedIndex == 0, "剪切提醒或独立显示默认值错误");
        options.LibraryPath.Text = new string('测', 520);
        Tick();
        Require(options.ResourceOptions.ScrollableHeight > 0, "长路径设置页无法滚动");
        options.ResourceOptions.ScrollToEnd();
        Tick();
        Require(options.ResourceOptions.VerticalOffset > 0 &&
            options.PickLibrary.TranslatePoint(new System.Windows.Point(0, options.PickLibrary.ActualHeight), options).Y < options.ActualHeight,
            "长路径遮挡资源库选择按钮");
        options.Independent.IsDropDownOpen = true;
        Tick();
        Require(options.Independent.ItemContainerGenerator.ContainerFromIndex(0) is ComboBoxItem { IsVisible: true } row &&
            row.Style == options.FindResource("PanelComboRow"), "主题下拉框未显示选项");
        options.Independent.IsDropDownOpen = false;
        Console.WriteLine("PASS  资源设置长路径滚动与主题下拉选项");
        FrameworkElement[] sections = [options.TabOptions, options.TextOptions, options.WorkspaceOptions, options.ResourceOptions];
        foreach (int index in new[] { 0, 3, 1, 3, 2, 3, 0 })
        {
            options.Sections.SelectedIndex = index;
            Tick();
            Require(sections[index].IsVisible && sections.Count(s => s.IsVisible) == 1, $"设置分类 {index} 显示异常或存在叠页");
        }
        Console.WriteLine("PASS  设置四个分类反复切换时仅显示当前页");
        options.Close();
        w.FollowConcept = true;
        w.RequestDetails(view, automatic: true);
        Require(details.IsVisible && !w.RightHost.IsVisible, "切换详情设置未生效");
        w.FollowConcept = false;
        Click(w.LibraryTab);
        Tick();
        if (Environment.GetEnvironmentVariable("CC_RAIL") is string rail) Snapshot(rail);
        Click(w.DetailsTab);
        Require(details.IsVisible && details.Reading && body.Text == markdownBody, "切换工具丢失正文");
        Click(w.LibraryTab);
        Click(w.CloseRightButton);
        Require(details.IsVisible && !w.LibraryTab.IsVisible, "关闭资源未回到详情");
        Click(w.CloseRightButton);
        w.ExpandDetails = false;
        w.RequestDetails(view, automatic: true);
        Require(!w.RightRail.IsVisible && !w.RightGrip.IsVisible, "最后一个工具关闭后未收起");
        w.ExpandDetails = true;
        w.RequestDetails(view, automatic: true);
        Require(details.IsVisible, "未自动展开详情");
        Console.WriteLine("PASS  左右分隔线、目录保留、右栏工具切换、自动跟随与正文状态");
        model.SaveTo(chart);
        Require(CanvasFile.Read(chart).Nodes.Single(n => n.Id == captain.Id).Body == markdownBody, "画布未保留 Markdown 源码");
        Click(details.Mode);
        Require(body.SelectedText == "守塔人" && !body.CanUndo && model.SaveStatus == "已保存" &&
            model.UndoCount == 0, "保存未清空撤销栈或影响选区");
        var loadedCaptain = model.Nodes.Single(n => n.Id == captain.Id);
        body.Text = previousBody;
        Require(model.SaveStatus == "未保存" && view.NavigateHistory(false, loadedCaptain) &&
            body.Text == markdownBody && model.SaveStatus == "已保存", "正文局部撤销未回到保存状态");
        Require(view.NavigateHistory(true, loadedCaptain) && body.Text == previousBody && model.SaveStatus == "未保存", "正文重做失败");
        Click(details.Mode);
        Require(view.Locate(guild.Id, null, null, "渡口商会") && details.Reader.IsVisible &&
            details.Placeholder.IsVisible && !ReadBody().Contains("三年前"), "空正文残留上一节点内容");
        Require(view.Locate(captain.Id, null, null, "沈岚"), "节点标题定位失败");
        Require(details.Reader.IsVisible && ReadBody().Contains("三年前") && !body.CanUndo, "换节点阅读内容或撤销记录串页");
        view.Viewport.Focus();
        view.Viewport.RaiseEvent(new KeyEventArgs(Keyboard.PrimaryDevice, PresentationSource.FromVisual(w),
            Environment.TickCount, Key.Escape) { RoutedEvent = Keyboard.PreviewKeyDownEvent });
        Require(details.Reader.IsVisible && !details.IsKeyboardFocusWithin, "画布 Esc 干扰右侧阅读");
        details.Reader.Focus();
        details.Reader.RaiseEvent(new KeyEventArgs(Keyboard.PrimaryDevice, PresentationSource.FromVisual(w),
            Environment.TickCount, Key.Escape) { RoutedEvent = Keyboard.PreviewKeyDownEvent });
        Require(body.IsVisible && details.TitleLabel.Text == "沈岚", "退出阅读时丢失节点");
        Click(details.Mode);
        Wait(w.JumpAsync(Find("旧友").Single()));
        Require(body.IsVisible && body.SelectedText == "旧友" && details.Reader.Document == null, "阅读时搜索定位失败");
        Click(details.Mode);
        Console.WriteLine("PASS  节点 Markdown 阅读、保存回读、撤销、切换与搜索定位");
        var currentDocument = details.Reader.Document;
        Wait(w.JumpAsync(Find("会长").Single()));
        Require(details.Mode.IsVisible && currentDocument != null && details.Reader.Document == currentDocument &&
            details.CurrentConcept?.Id == captain.Id && model.Edges.Count == 3, "关系定位时丢失概念正文");
        Wait(w.JumpAsync(Find("渡口商会").Single(h => h.Node == guild.Id)));
        Require(view.Details.TitleLabel.Text == "渡口商会", "同名正文和标题混淆");
        Console.WriteLine("PASS 6/17  跨目录、未保存画布正文、关系及标题跳转");
        Wait(w.JumpAsync(Find("旧址").Single()));
        Require(vm.TabManager.SelectedItem == tab &&
            ((ConceptCanvas.TextEditor.TextPageView)vm.CurrentPage!).Editor.SelectedText == "旧址", "未保存文本定位失败");
        var md = (ConceptCanvas.TextEditor.TextPageView)vm.CurrentPage!;
        Require(md.Mode.IsVisible, "Markdown 入口缺失");
        string original = md.Editor.Text;
        md.Editor.SelectAll();
        md.Editor.SelectedText = "# 白塔\r\n\r\n**雾港** · 西岸航标，守塔人称它为 *归帆之眼*。\r\n\r\n" +
            "> 雾起时，第三声钟响之前，船只不得离开旧址。\r\n\r\n## 守塔人\r\n\r\n" +
            "| 姓名 | 身份 | 去向 |\r\n| --- | --- | --- |\r\n| 沈岚 | 前任守塔人 | 渡口商会 |\r\n| 林远 | 学徒 | 下落不明 |\r\n\r\n" +
            "## 线索\r\n\r\n- 钟楼的钥匙交给了谁？\r\n- 参见 [渡口商会](商会.md) 的航行日志。\r\n\r\n~~~text\r\n档案编号   WH-03\r\n~~~";
        md.Editor.Select(2, 2);
        Click(md.Mode);
        Tick();
        w.UpdateLayout();
        var doc = md.Reader.Document!;
        Require(double.IsPositiveInfinity(md.Reader.MaxWidth) && md.Reader.Margin == md.SourcePane.Margin,
            "Markdown 阅读区宽度受限或外边距不一致");
        var rendered = new System.Windows.Documents.TextRange(doc.ContentStart, doc.ContentEnd).Text;
        Require(md.Reader.IsVisible && !md.Editor.IsVisible && rendered.Contains("雾港") &&
            !rendered.Contains("**") && doc.Blocks.OfType<System.Windows.Documents.Table>().Any() &&
            doc.Blocks.OfType<System.Windows.Documents.List>().Any() && text.Status == "未保存" &&
            File.ReadAllText(first) == "灯塔", "阅读未使用未保存的 Markdown 或写入磁盘");
        if (Environment.GetEnvironmentVariable("CC_MD") is string image) Snapshot(image);
        var settings = ConceptCanvas.TextEditor.TextDisplaySettings.Current;
        int oldSize = settings.FontSize;
        settings.FontSize = oldSize + 2;
        Tick();
        Require(md.Reader.Document.FontSize == oldSize + 2, "阅读字号未同步");
        var before = vm.TabManager.IndexOf(tab);
        var split = w.DetachTextAsync(tab, w.PointToScreen(new System.Windows.Point(180, 90)));
        Wait(split);
        var separate = split.Result!;
        Require(separate.IsVisible && separate.Host.Content == md && md.Reader.IsVisible &&
            !vm.TabManager.Tabs.Contains(tab), "分离没有保留原阅读视图");
        Wait(vm.OpenLocalFileAsync(first));
        Require(!vm.TabManager.Tabs.Contains(tab) && vm.Navigation.OpenPages.Count(t => t == tab) == 1 &&
            separate.Controller == text, "独立页重复打开");
        Respond(dialog => dialog.Close());
        separate.Close();
        Require(separate.IsVisible && md.Reader.IsVisible, "取消关闭后丢失独立页");
        Wait(w.DockTextAsync(separate));
        Require(!separate.IsVisible && vm.TabManager.IndexOf(tab) == before && vm.CurrentPage == md &&
            md.Reader.IsVisible, "停靠没有恢复原标签或阅读模式");
        settings.FontSize = oldSize;
        Tick();
        Click(md.Mode);
        Require(md.Editor.SelectedText == "白塔" && md.Editor.CanUndo, "选区或撤销栈丢失");
        md.Editor.Undo();
        Require(md.Editor.Text == original && text.Content == original, "阅读后撤销失败");
        Click(md.Mode);
        split = w.DetachTextAsync(tab, w.PointToScreen(new System.Windows.Point(180, 90)));
        Wait(split);
        Wait(w.JumpAsync(Find("旧址").Single()));
        Require(md.Editor.IsVisible && md.Editor.SelectedText == "旧址", "未定位到独立窗口中的改动");
        Wait(w.DockTextAsync(split.Result!));
        Console.WriteLine("PASS  文本独立窗口、去重、取消关闭、阅读模式、撤销、搜索与停靠");
        Require(md.Editor.IsVisible && md.Editor.SelectedText == "旧址", "阅读模式下检索定位失败");
        Console.WriteLine("PASS  Markdown 排版、未保存内容、选区、撤销与搜索定位");
        Wait(w.JumpAsync(Find("旧港重开").Single()));
        Require(!((ConceptCanvas.TextEditor.TextPageView)vm.CurrentPage!).Mode.IsVisible, "TXT 显示阅读入口");
        Require(((ConceptCanvas.TextEditor.TextPageView)vm.CurrentPage!).Editor.SelectedText == "旧港重开", "换行后定位失败");
        Wait(w.JumpAsync(Find("旧港关系图").Single()));
        Require(vm.CurrentPage == view && Find("白塔.md").Length == 2, "文件名检索错误");
        Console.WriteLine("PASS 7/17  同名文件、未保存文本和混合换行定位");
        File.WriteAllText(Path.Combine(root, "损坏.ccanvas"), "{");
        Require(Find("旧址").Length == 1 && w.SearchStatus.Text.Contains("跳过 1"), "损坏文件中断搜索");
        File.WriteAllLines(Path.Combine(root, "日志.log"), Enumerable.Repeat("测试记录", 215));
        Require(Find("测试记录").Length == 200, "结果上限失效");
        var pending = w.SearchAsync();
        w.Query.Clear();
        Wait(pending);
        Require(tree.IsVisible && w.Matches.Items.Count == 0, "旧结果覆盖目录");
        Console.WriteLine("PASS 8/17  损坏文件隔离、结果上限和取消");
        count++; // 搜索新打开故事年表
        // 原生窗口还受屏幕工作区最小比例限制，直接约束内容区。
        ((FrameworkElement)w.Content).HorizontalAlignment = HorizontalAlignment.Left;
        ((FrameworkElement)w.Content).VerticalAlignment = VerticalAlignment.Top;
        ((FrameworkElement)w.Content).Width = w.MinWidth;
        ((FrameworkElement)w.Content).Height = w.MinHeight;
        Tick();
        w.UpdateLayout();
        // Layout rounding at non-integral DPI can shift a boundary by one physical pixel.
        double pixel = 1 / System.Windows.Media.VisualTreeHelper.GetDpi(w).DpiScaleX;
        Require(w.CurrentPageHost.ActualWidth >= 240 - pixel && w.FolderPanel.ActualWidth >= 126 - pixel &&
            w.CurrentPageHost.ActualWidth + w.LeftRail.ActualWidth + w.RightRail.ActualWidth <= w.MinWidth, "窄窗口目录过宽");
        if (Environment.GetEnvironmentVariable("CC_SMALL") is string small) Snapshot(small);
        var narrowCanvas = (CanvasPageView)vm.CurrentPage!;
        narrowCanvas.CheckRelationOverlay(w);
        Console.WriteLine("PASS  窄画布的关系弹层跨越侧栏，确认按钮完整可见");
        Console.WriteLine("PASS 9/17  目录按 Enter 打开画布，重复打开切回原标签");
        Wait(Task.WhenAll(w.ReadFolderAsync(root), w.ReadFolderAsync(b)));
        Require(Equals(w.FolderTitle.ToolTip, b) && tree.Items.Count == 1 && text.Content == "灯塔旧址"
            && page.SaveStatus == "未保存" && vm.TabManager.Tabs.Count == count + 3, "切换目录影响标签");
        Wait(vm.OpenLocalFileAsync(path));
        Require(((CanvasPageView)vm.CurrentPage!).DataContext == page, "原画布未恢复");
        Console.WriteLine("PASS 10/17  切换目录保留未保存的文本和画布");

        TextBox Start(Button button, ItemsControl parent)
        {
            button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Tick();
            while (parent.Items.Count == 0 || ((TreeViewItem)parent.Items[0]).Header is not StackPanel) Tick();
            w.UpdateLayout();
            return ((StackPanel)((TreeViewItem)parent.Items[0]).Header).Children.OfType<TextBox>().Single();
        }
        void TypeName(TextBox input, string value, Key key = Key.Enter)
        {
            input.Text = value;
            input.RaiseEvent(new KeyEventArgs(Keyboard.PrimaryDevice, PresentationSource.FromVisual(w),
                Environment.TickCount, key) { RoutedEvent = Keyboard.PreviewKeyDownEvent });
            Tick();
            w.UpdateLayout();
        }
        var create = Start(w.AddFolder, tree);
        TypeName(create, "取消创建", Key.Escape);
        Require(!Directory.Exists(Path.Combine(b, "取消创建")) && tree.Items.Count == 1, "取消后残留目录");
        var rootMenu = tree.ContextMenu!;
        ((MenuItem)rootMenu.Items[2]).RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
        Tick();
        create = ((StackPanel)((TreeViewItem)tree.Items[0]).Header).Children.OfType<TextBox>().Single();
        TypeName(create, "档案");
        var sub = (TreeViewItem)tree.Items[0];
        string archive = Path.Combine(b, "档案");
        Require(Equals(sub.ToolTip, archive) && Directory.Exists(archive) && sub.IsSelected, "新目录位置错误");
        typeof(MainWindow).GetField("_menuTarget", System.Reflection.BindingFlags.Instance |
            System.Reflection.BindingFlags.NonPublic)!.SetValue(w, sub);
        var renameItem = rootMenu.Items.OfType<MenuItem>().Single(item => Equals(item.Header, "重命名"));
        renameItem.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
        Tick();
        create = ((StackPanel)((TreeViewItem)tree.Items[0]).Header).Children.OfType<TextBox>().Single();
        Require(create.Text == "档案", "重命名未带入当前目录名");
        TypeName(create, "新档案");
        archive = Path.Combine(b, "新档案");
        for (int i = 0; i < 100 && !tree.Items.OfType<TreeViewItem>().Any(t => Equals(t.ToolTip, archive)); i++) Tick();
        sub = tree.Items.OfType<TreeViewItem>().Single(t => Equals(t.ToolTip, archive));
        Require(Directory.Exists(archive) && !Directory.Exists(Path.Combine(b, "档案")), "行内重命名失败");
        create = Start(w.AddNote, sub);
        Require(create.Text.EndsWith(".md") && sub.IsExpanded, "子目录新建缺少默认扩展名");
        Require(sub.Items.Count == 1 && create.ActualWidth > 70, "空目录占位或输入框异常");
        if (Environment.GetEnvironmentVariable("CC_NARROW") is string narrow) Snapshot(narrow);
        ((FrameworkElement)w.Content).ClearValue(FrameworkElement.WidthProperty);
        ((FrameworkElement)w.Content).ClearValue(FrameworkElement.HeightProperty);
        Tick();
        w.UpdateLayout();
        Require(create.ActualWidth > 110, "输入框未跟随宽度变化");
        if (Environment.GetEnvironmentVariable("CC_CREATE") is string newEntryPreview) Snapshot(newEntryPreview);
        Console.WriteLine("PASS 11/17  取消、创建目录、展开子目录与默认扩展名");
        int existing = vm.TabManager.Tabs.Count;
        foreach (string invalid in new[] { "", "..", @"..\越界", "a/b", "NUL.txt", "坏名.", "x.exe", ".md" })
        {
            TypeName(create, invalid);
            Require(create.IsVisible && create.Text == invalid && !Directory.EnumerateFileSystemEntries(archive).Any()
                && vm.TabManager.Tabs.Count == existing, "错误名称未被拦截：" + invalid);
        }
        TypeName(create, "白塔");
        string created = Path.Combine(archive, "白塔.md");
        Require(File.Exists(created), "确认后没有创建文本");
        while (vm.TabManager.Tabs.Count == existing) Tick();
        ((ConceptCanvas.TextEditor.TextPageView)vm.CurrentPage!).Editor.AppendText("北塔笔记");
        var noteView = (ConceptCanvas.TextEditor.TextPageView)vm.CurrentPage!;
        Click(noteView.Mode);
        Wait(vm.SaveCurrentPageAsync());
        Require(noteView.Reader.IsVisible, "保存时退出了阅读视图");
        Click(noteView.Mode);
        Require(File.ReadAllText(created) == "北塔笔记" && Find("北塔笔记").Single().Path == created, "保存或检索位置错误");
        w.Query.Clear();
        Wait(vm.OpenLocalFileAsync(created));
        create = Start(w.AddNote, sub);
        TypeName(create, "白塔.MD");
        Require(create.IsVisible && File.ReadAllText(created) == "北塔笔记", "同名覆盖");
        TypeName(create, "附录.txt");
        while (vm.TabManager.Tabs.Count < existing + 2) Tick();
        Require(File.Exists(Path.Combine(archive, "附录.txt")), "显式扩展名错误");
        Console.WriteLine("PASS 12/17  非法名称、同名保护、指定目录保存与检索");
        create = Start(w.AddChart, sub);
        TypeName(create, "北塔关系");
        while (vm.TabManager.Tabs.Count < existing + 3) Tick();
        string newChart = Path.Combine(archive, "北塔关系.ccanvas");
        var empty = CanvasFile.Read(newChart);
        Require(empty.Nodes.Count == 0 && empty.Edges.Count == 0 && empty.Zoom == 1, "空画布无效");
        var current = (CanvasPageController)((CanvasPageView)vm.CurrentPage!).DataContext;
        current.Add(1, 2).Name = "城主";
        current.SaveTo(newChart);
        create = Start(w.AddChart, sub);
        TypeName(create, "北塔关系.ccanvas");
        Require(create.IsVisible && CanvasFile.Read(newChart).Nodes.Single().Name == "城主", "画布重名覆盖");
        TypeName(create, "北塔关系", Key.Escape);
        Console.WriteLine("PASS 13/17  空画布创建、修改读回和重名保护");
        create = Start(w.AddNote, sub);
        Wait(w.ReadFolderAsync(root));
        Require(!create.IsVisible && !File.Exists(Path.Combine(archive, "未命名.md")), "切换目录残留输入");
        Wait(vm.OpenLocalFileAsync(path));
        Console.WriteLine("PASS 14/17  切换目录取消新建并保留已打开页面");

        page.SaveTo(path);
        model.SaveTo(chart);
        var drafts = new List<string>();
        for (int i = 0; i < 2; i++)
        {
            Wait(vm.OpenPageAsync(PageDefinition.Text, "草稿.txt",
                new PageOpenOptions { TextPrefix = "草稿", TextExtension = ".txt" }));
            var draftTab = vm.TabManager.SelectedItem!;
            vm.PageManager.TryGetState(draftTab.PageId, out var draft);
            drafts.Add(draft!.Path);
            Require(draftTab.Title == Path.GetFileName(draft.Path) && !File.Exists(draft.Path), "草稿路径不符");
        }
        Require(drafts[0] != drafts[1], "同名新草稿共用保存目标");
        void Respond(Action<UnsavedChangesWindow> action)
        {
            w.Dispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle, new Action(() =>
            {
                var dialog = Application.Current.Windows.OfType<UnsavedChangesWindow>().Single();
                action(dialog);
            }));
        }
        void Click(Button button) => button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        bool prompted = false;
        Respond(dialog => {
            prompted = Equals(dialog.TargetPath.ToolTip, first) && dialog.TargetPath.Text.EndsWith(@"人物\白塔.md") && dialog.SaveButton.IsVisible;
            if (Environment.GetEnvironmentVariable("CC_DIALOG") is string screenshot)
            {
                dialog.UpdateLayout();
                var visual = (FrameworkElement)dialog.Content;
                var bitmap = new System.Windows.Media.Imaging.RenderTargetBitmap((int)dialog.ActualWidth,
                    (int)dialog.ActualHeight, 96, 96, System.Windows.Media.PixelFormats.Pbgra32);
                bitmap.Render(visual);
                var png = new System.Windows.Media.Imaging.PngBitmapEncoder();
                png.Frames.Add(System.Windows.Media.Imaging.BitmapFrame.Create(bitmap));
                using var stream = File.Create(screenshot);
                png.Save(stream);
            }
            dialog.Close();
        });
        w.Close();
        Require(prompted && w.IsVisible && text.Content == "灯塔旧址" && File.ReadAllText(first) == "灯塔"
            && vm.TabManager.Tabs.Contains(tab), "退出未保护后台文本");
        Require(!File.Exists(MainWindow.SessionPath), "取消退出写入会话");
        Console.WriteLine("PASS 15/17  退出提示后台文本，取消保留修改");

        bool failed = false;
        using (File.Open(first, FileMode.Open, FileAccess.Read, FileShare.Read))
        {
            Respond(dialog => {
                Click(dialog.SaveButton);
                failed = dialog.IsVisible && dialog.SaveError.Visibility == Visibility.Visible;
                if (dialog.IsVisible) dialog.Close();
            });
            w.MainTabStrip.CloseTab(tab);
            Tick();
        }
        Require(failed && vm.TabManager.Tabs.Contains(tab) && text.Status == "未保存" &&
            File.ReadAllText(first) == "灯塔", "写入失败仍关闭或原文损坏");
        File.SetAttributes(first, File.GetAttributes(first) | FileAttributes.ReadOnly);
        try
        {
            Respond(dialog => {
                Click(dialog.SaveButton);
                failed = dialog.IsVisible && dialog.SaveError.Text.Contains("只读");
                if (dialog.IsVisible) dialog.Close();
            });
            w.Close();
            Require(failed && w.IsVisible && File.GetAttributes(first).HasFlag(FileAttributes.ReadOnly)
                && File.ReadAllText(first) == "灯塔", "只读文件被覆盖");
        }
        finally { File.SetAttributes(first, File.GetAttributes(first) & ~FileAttributes.ReadOnly); }
        Console.WriteLine("PASS 16/17  占用与只读失败后保留原文件和标签");

        Wait(vm.OpenLocalFileAsync(second));
        var other = vm.TabManager.SelectedItem!;
        var editor = ((ConceptCanvas.TextEditor.TextPageView)vm.CurrentPage!).Editor;
        editor.AppendText("旧址");
        var decisions = new List<string>();
        Respond(dialog => {
            decisions.Add((string)dialog.TargetPath.ToolTip);
            Click(dialog.SaveButton);
            Respond(next => { decisions.Add((string)next.TargetPath.ToolTip); next.Close(); });
        });
        w.Close();
        Require(w.IsVisible && decisions.SequenceEqual(new[] { first, second }) &&
            File.ReadAllText(first) == "灯塔旧址" && File.ReadAllText(second) == "商会" &&
            editor.Text == "商会旧址" && vm.TabManager.Tabs.Contains(tab), "同名文件保存或取消错误");
        Respond(dialog => Click(dialog.DiscardButton));
        w.MainTabStrip.CloseTab(other);
        Tick();
        Require(!vm.TabManager.Tabs.Contains(other) && File.ReadAllText(second) == "商会", "放弃更改失败");
        Wait(vm.OpenLocalFileAsync(first));
        w.ChangeEntry(first, false, b, "新址.md", "移动");
        string changed = Path.Combine(b, "新址.md");
        Require(text.FilePath == changed && tab.Title == "新址.md", "重命名未同步");
        ((ConceptCanvas.TextEditor.TextPageView)vm.CurrentPage!).Editor.AppendText("重建");
        vm.TabManager.PinTab(tab);
        if (!w.FolderPanel.IsVisible) Click(w.ProjectButton);
        Tick();
        Resize(w.LeftGrip, 24);
        double savedLeft = w.LeftRail.ActualWidth;
        Click(w.ProjectButton);
        Respond(dialog => Click(dialog.SaveButton));
        w.Close();
        Require(!w.IsVisible && !File.Exists(first) && File.ReadAllText(changed) == "灯塔旧址重建", "保存后未正常退出");
        Console.WriteLine("PASS 17/17  同名文件分别保存、取消、放弃及保存退出");
        Require(File.Exists(MainWindow.SessionPath), "退出未记录会话");
        MainWindow Restart()
        {
            var next = new MainWindow { Opacity = 0 };
            next.Show();
            Tick();
            Wait(next.SessionReady);
            return next;
        }
        var again = Restart();
        var restored = (MainWindowViewModel)again.DataContext;
        string[] Paths(MainWindowViewModel context) => context.TabManager.Tabs.Select(t =>
            context.PageManager.TryGetState(t.PageId, out var state) ? state!.Path : "").ToArray();
        var expected = Paths(vm).Where(p => p.Length == 0 || File.Exists(p)).ToArray();
        Require(Paths(restored).SequenceEqual(expected) && restored.TabManager.Tabs[0].IsPinned &&
            restored.TabManager.SelectedItem == restored.TabManager.Tabs[0] &&
            restored.CurrentPage is ConceptCanvas.TextEditor.TextPageView currentText &&
            currentText.Editor.Text == "灯塔旧址重建", "恢复顺序、固定标签、当前页或文件内容错误");
        Require(Equals(again.FolderTitle.ToolTip, root) && !again.FolderPanel.IsVisible, "目录或收起状态未恢复");
        Click(again.ProjectButton);
        Tick();
        Require(Math.Abs(again.LeftRail.ActualWidth - savedLeft) < 2, "重启后未恢复用户设置的栏宽");
        Click(again.ProjectButton);
        string recorded = File.ReadAllText(MainWindow.SessionPath);
        ((ConceptCanvas.TextEditor.TextPageView)restored.CurrentPage!).Editor.AppendText("临时改动");
        var pinned = restored.TabManager.SelectedItem!;
        var floating = again.DetachTextAsync(pinned, again.PointToScreen(new System.Windows.Point(100, 80)));
        Wait(floating);
        Respond(dialog => dialog.Close());
        again.Close();
        Require(floating.Result!.IsVisible && pinned.IsPinned, "取消退出后独立页丢失");
        Require(again.IsVisible && recorded == File.ReadAllText(MainWindow.SessionPath), "取消退出覆盖原会话");
        Respond(dialog => Click(dialog.DiscardButton));
        again.Close();
        Require(!floating.Result!.IsVisible && !restored.PageManager.TryGetController(pinned.PageId, out _),
            "主窗口退出后未释放独立页");
        File.Move(changed, first);
        File.WriteAllText(chart, "{");
        var partial = Restart();
        var remaining = (MainWindowViewModel)partial.DataContext;
        Require(partial.SessionNotice.IsVisible && !Paths(remaining).Contains(changed) &&
            !Paths(remaining).Contains(chart) && Paths(remaining).Contains(path), "一个失效文件中断了恢复");
        partial.Close();
        var saved = System.Text.Json.Nodes.JsonNode.Parse(File.ReadAllText(MainWindow.SessionPath))!;
        saved["Folder"] = Path.Combine(root, "不存在的目录");
        var savedTabs = saved["Tabs"]!.AsArray();
        savedTabs.Add(savedTabs[0]!.DeepClone());
        File.WriteAllText(MainWindow.SessionPath, saved.ToJsonString());
        var missingRoot = Restart();
        var valid = (MainWindowViewModel)missingRoot.DataContext;
        Require(!missingRoot.FolderPanel.IsVisible && missingRoot.SessionNotice.IsVisible &&
            Paths(valid).Contains(path) && Paths(valid).Distinct().Count() == valid.TabManager.Count,
            "失效目录影响文件恢复或重复路径产生多个标签");
        missingRoot.Close();
        File.WriteAllText(MainWindow.SessionPath, "{");
        var fallback = Restart();
        var home = (MainWindowViewModel)fallback.DataContext;
        Require(fallback.SessionNotice.IsVisible && home.TabManager.SelectedItem?.Definition.Type == PageType.startPage,
            "损坏会话未回到主页");
        Wait(home.Navigation.CloseTabAsync(home.TabManager.SelectedItem!));
        fallback.Close();
        var emptyWindow = Restart();
        Require(!((MainWindowViewModel)emptyWindow.DataContext).TabManager.HasTabs, "主动清空标签后出现多余主页");
        var single = (MainWindowViewModel)emptyWindow.DataContext;
        Wait(single.OpenLocalFileAsync(first));
        var only = single.TabManager.SelectedItem!;
        single.TabManager.PinTab(only);
        var last = emptyWindow.DetachTextAsync(only, emptyWindow.PointToScreen(new System.Windows.Point(90, 80)));
        Wait(last);
        Require(!single.TabManager.HasTabs && single.CurrentPage == null &&
            single.Navigation.OpenPages.Single() == only, "移出最后一页后主窗口残留内容");
        Require(emptyWindow.PreviewTextDock(emptyWindow.MainTabStrip.PointToScreen(new System.Windows.Point(10, 10))),
            "空标签栏无法接收文本窗口");
        emptyWindow.PreviewTextDock(null);
        Wait(emptyWindow.DockTextAsync(last.Result!));
        Require(single.TabManager.SelectedItem == only && only.IsPinned, "未恢复唯一固定标签");
        last = emptyWindow.DetachTextAsync(only, emptyWindow.PointToScreen(new System.Windows.Point(90, 80)));
        Wait(last);
        last.Result!.Page.Editor.AppendText("独立保存");
        Respond(dialog => Click(dialog.SaveButton));
        last.Result.Close();
        Require(File.ReadAllText(first).EndsWith("独立保存") && !single.Navigation.OpenPages.Any() &&
            !single.PageManager.TryGetController(only.PageId, out _), "单独保存关闭未写入或释放");
        emptyWindow.Close();
        Console.WriteLine("PASS  最后一个固定标签分离、空栏停靠与独立保存关闭");
        Console.WriteLine("PASS  会话恢复、固定顺序、当前页、目录显隐、失效路径与损坏记录");
    }

}
