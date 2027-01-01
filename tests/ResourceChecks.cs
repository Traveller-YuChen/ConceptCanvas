using ConceptCanvas.ResourceManagement;
using ConceptCanvas.Shell;
using ConceptCanvas.Workspace;
using System.IO;
using System.Windows;
using System.Windows.Media.Imaging;
using static ConceptCanvas.CanvasEditor.ElementChecks;

namespace ConceptCanvas.CanvasEditor;

internal static class ResourceChecks
{
    private sealed class TestClock : TimeProvider
    {
        internal DateTimeOffset Now = DateTimeOffset.UtcNow;
        public override DateTimeOffset GetUtcNow() => Now;
    }

    private static void CheckExpiry(string file, Action<Task> wait)
    {
        var manager = new ResourceManager(Path.GetFullPath("到期测试库"));
        var store = manager.Store;
        var clock = new TestClock();
        var plan = store.Schedule(Job.Recycle).Plan;
        JobResult Run() => store.ExpireBackups(plan, clock, default, () => { });
        Check(!plan.Enabled && plan.Retention == 30 && Run().State == "已跳过", "默认清理未关闭");
        ImageResource Add()
        {
            var task = manager.ImportAsync(file, true);
            wait(task);
            return task.Result;
        }
        var images = Enumerable.Range(0, 5).Select(_ => Add()).ToArray();
        store.Link(Path.GetFullPath("预告项目"), images[0].Id, "人物", "引用保护");
        store.Trash(store.PlanTrash(images));
        plan = plan with { Enabled = true };
        store.Configure(plan);
        clock.Now = DateTimeOffset.UtcNow.AddDays(28);
        Check(Run().Count == 0 && store.Notices().Count == 0, "提前预告");
        clock.Now = clock.Now.AddDays(12);
        var result = Run();
        Check(result.State == "成功" && result.Count == 0 && store.Notices().Count == 1, "补发预告异常 " + result.Detail);
        var notice = store.Notices().Single();
        var window = new RecycleWindow(manager, notice.Key) { Opacity = 0 };
        window.Show();
        wait(window.Pending);
        Check(window.Entries.Items.Count == 4 && notice.Automatic, "预告未排除引用或定位异常");
        window.Close();
        var rows = store.BinItems().ToDictionary(r => r.Original!.Id);
        string Backup(int n) => LibraryRoot.BackupFile(manager.Root, rows[images[n].Id].Leaf);
        store.Restore(rows[images[1].Id], false);
        clock.Now = clock.Now.AddHours(23);
        Check(Run().Count == 0 && store.Notices().Count == 1 && store.WarnedLeaves(notice.Key).Count == 3,
            "重复预告、恢复失效或宽限期异常");
        store.UpdateNotices(null, true);
        File.WriteAllText(Backup(2), "损坏");
        File.SetLastWriteTimeUtc(Backup(3), DateTime.UtcNow.AddDays(-3));
        clock.Now = clock.Now.AddHours(1);
        result = Run();
        Check(result.Count == 1 && !File.Exists(Backup(4)) && File.Exists(Backup(0)) && File.Exists(Backup(2)) &&
            File.Exists(Backup(3)) && store.ListImages().Any(i => i.Id == images[1].Id), "清理范围错误 " + result.Detail);
        Console.WriteLine("PASS  回收站预告定位、补发去重、引用保护、恢复、24 小时边界、损坏与变更保护");
        var group = store.Notices().Single().Key;
        plan = plan with { Retention = 31 };
        store.Configure(plan);
        clock.Now = clock.Now.AddDays(2);
        Check(store.WarnedLeaves(group).Count == 0 && Run().Count == 0 && File.Exists(Backup(3)), "修改期限沿用旧预告");
        store.Configure(plan with { Enabled = false });
        clock.Now = clock.Now.AddDays(2);
        Check(Run().Count == 0 && File.Exists(Backup(3)), "停用后旧任务仍清理");
        Console.WriteLine("PASS  回收站期限变更、停用和过期计划拦截");
    }

    private static void CheckNotices(MainWindow window, string file, Action<Task> wait)
    {
        var manager = new ResourceManager(Path.GetFullPath("通知图库"));
        var store = manager.Store;
        void Import(string folder, params string[] paths) =>
            wait(manager.ImportBatchAsync(new(paths, null, folder, false, new BrowserPreferences()),
                _ => throw new Exception("意外冲突"), CancellationToken.None));
        Import("images", file);
        Import("images/copies", file);
        Import("images/mixed", file, file + ".missing.png");
        var rows = new ResourceStore(manager.Root).Notices();
        Check(rows.Count == 3 && rows[0].Automatic && rows[0].Target == "errors" &&
            rows[1].Target == "duplicates" && rows[2].Target == "batch" &&
            rows.Skip(1).All(n => !n.Automatic), "导入通知分类或持久化异常" + string.Join("/", rows.Select(n => n.Summary + n.Target)));
        var history = new ImportHistoryWindow(store, [store.NoticeBatch(rows[0].Key)!], false, true) { Opacity = 0 };
        history.Show();
        wait(history.Pending);
        Check(history.Results.Items.Count == 1, "未筛选失败项");
        history.Close();
        store.UpdateNotices(rows[0].Id, true);
        Check(store.Notices().Count == 2 && store.NoticeBatch(rows[0].Key) != null, "删除通知破坏批次");
        Console.WriteLine("PASS  导入通知持久化、重复静默、失败项定位、独立删除与任务精确定位");

        var panel = window.Notices;
        var shared = ResourceManager.Shared.Store;
        shared.UpdateNotices(null, true);
        var editor = new System.Windows.Controls.TextBox();
        window.GuideArea.Children.Add(editor);
        window.Activate();
        window.UpdateLayout();
        editor.Focus();
        void Post(bool automatic)
        {
            shared.Publish("测试导入", "测试", "batch", "已过期", "", automatic);
            wait(Task.CompletedTask);
            wait(panel.Pending);
        }
        Post(false);
        Check(panel.Cards.Items.Count == 0 && window.UnreadBadge.Visibility == Visibility.Visible, "静默提醒异常");
        Post(true);
        Post(true);
        var card = panel.Cards.Items.Cast<NoticePanel.Card>().Single();
        Check(card.Count == 2 && editor.IsKeyboardFocusWithin, "提醒未合并或焦点丢失");
        window.GuideArea.Children.Remove(editor);
        card.Paused = true;
        panel.Advance(61000);
        Check(panel.Cards.Items.Count == 1, "悬停时卡片消失");
        card.Paused = false;
        panel.Advance(60000);
        Check(panel.Cards.Items.Count == 0 && shared.Notices().Count == 3, "超时影响通知历史");
        window.Bell.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Button.ClickEvent));
        wait(panel.Pending);
        Check(panel.IsOpen && panel.Records.Items.Count == 3, "铃铛未打开通知");
        panel.UnreadOnly.IsChecked = true;
        wait(panel.OpenAsync(card.Latest));
        Check(panel.Status.Text.Contains("失效") && panel.Records.Items.Count == 2, "失效通知或未读筛选异常");
        panel.ReadAll.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Button.ClickEvent));
        wait(panel.Pending);
        Check(panel.Records.Items.Count == 0 && shared.Notices().All(n => !n.Unread), "全部已读异常");
        panel.UnreadOnly.IsChecked = false;
        panel.SetOpen(false);
        shared.UpdateNotices(null, true);
        Console.WriteLine("PASS  通知不抢焦点、合并、暂停、超时、未读筛选、失效目标与全部已读");
    }

    private static void CheckJobs(string file, Action<Task> wait)
    {
        var manager = new ResourceManager(Path.GetFullPath("任务调度库"));
        var store = manager.Store;
        var window = new MaintenanceWindow(manager) { Opacity = 0 };
        window.Show();
        wait(window.Pending);
        Check(window.Jobs.Items.Count == 8 && window.Limit.Text == "50", "任务默认值错误");
        void Click(System.Windows.Controls.Button button)
        {
            button.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Button.ClickEvent));
            wait(window.Pending);
        }
        window.Enabled.IsChecked = false;
        window.Period.Text = "3";
        Click(window.Save);
        var saved = new ResourceStore(manager.Root).Schedule(Job.Uncheck);
        Check(saved.Next == null && saved.Plan.Period == 3, "任务启停或持久化异常");
        window.Period.Text = "0";
        Click(window.Save);
        Check(store.Schedule(Job.Uncheck).Plan.Period == 3, "无效周期写入");
        Click(window.Reset);
        Check(store.Schedule(Job.Uncheck).Plan == JobPlan.Default(Job.Uncheck), "默认值恢复失败");
        window.Close();
        DateTime now = DateTime.Now;
        wait(manager.CheckScheduleAsync(now));
        wait(manager.CheckScheduleAsync(now.AddDays(9)));
        wait(manager.CheckScheduleAsync(now.AddDays(9)));
        Check(store.JobHistory(Job.Uncheck).Count == 2 && store.JobHistory(Job.Scan).Count == 0 &&
            store.JobHistory(Job.Audit).Count == 0, "错过多日未合并补跑或停用任务自动执行");
        Console.WriteLine("PASS  调度窗口、设置校验、重开持久化、恢复默认、停用与多日补跑");
        var first = manager.ImportAsync(file, true);
        wait(first);
        wait(manager.ImportAsync(file, true));
        using var resume = new ManualResetEventSlim();
        var begun = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        var scan = manager.RunJobAsync(Job.Scan, default, _ =>
        {
            begun.TrySetResult(true);
            resume.Wait(4000);
        });
        wait(begun.Task.WaitAsync(TimeSpan.FromSeconds(4)));
        try
        {
            var again = manager.RunJobAsync(Job.Scan);
            wait(again);
            Check(again.Result.State == "已跳过", "同一任务重入");
            var audit = manager.RunJobAsync(Job.Audit);
            wait(Task.Delay(50));
            Check(!audit.IsCompleted, "维护任务并行写入");
            manager.Cancel(Job.Audit);
            wait(audit);
            Check(audit.Result.State == "已取消", "排队任务未取消");
            manager.Cancel(Job.Scan);
        }
        finally { resume.Set(); }
        wait(scan);
        Check(scan.Result.State == "已取消" && scan.Result.Batch!.State == "已取消" &&
            store.JobHistory(Job.Scan).Single().Contains("已取消"), "扫描取消或历史错误");
        var busy = Path.Combine(manager.Root, first.Result.RelativePath);
        using (File.Open(busy, FileMode.Open, FileAccess.Read, FileShare.None))
        {
            var blocked = manager.RunJobAsync(Job.Scan);
            wait(blocked);
            var alert = store.Notices().First();
            Check(alert.Automatic && alert.Key == Job.Scan.ToString() && alert.Stamp != "" &&
                store.JobHistory(Job.Scan, alert.Stamp).Count == 1, "通知未定位到本次失败");
            var detail = new MaintenanceWindow(manager, Job.Scan, alert.Stamp) { Opacity = 0 };
            detail.Show();
            wait(detail.Pending);
            Check(detail.History.Items.Count == 1, "任务通知显示了其他执行记录");
            detail.Close();
            Check(blocked.Result.State == "部分失败" && store.JobHistory(Job.Scan)[0].Contains("重试 1 次"), "文件占用重试错误");
        }
        Console.WriteLine("PASS  串行执行、同任务去重、等待与扫描取消、文件占用重试及部分失败");
        var complete = manager.RunJobAsync(Job.Scan);
        wait(complete);
        string pending = complete.Result.Batch!.Id;
        var empty = new ImportBatch(Guid.NewGuid().ToString("N"), "2020-01-01 00:00:00", "无关联历史");
        store.BeginImport(empty);
        empty.State = "完成";
        store.SaveImport(empty, -1);
        store.Clean(JobPlan.Default(Job.Imports), now.AddDays(200), default);
        Check(store.History().Any(h => h.Id == pending) && !store.History().Any(h => h.Id == empty.Id),
            "历史清理误删未处理组或遗留无关联批次");
        var success = store.Schedule(Job.Scan).Success;
        store.Clean(JobPlan.Default(Job.Logs), now.AddDays(31), default);
        Check(success != null && store.Schedule(Job.Scan).Success == success && store.JobHistory(Job.Scan).Count == 0,
            "日志清理破坏调度状态");
        var gate = new ResourceManager(Path.GetFullPath("数量触发调度库"));
        var policy = JobPlan.Default(Job.Uncheck) with { Threshold = 2, Enabled = false };
        gate.Store.Configure(policy);
        void AddBatch(string folder)
        {
            var import = gate.ImportBatchAsync(new([file], Path.GetFullPath("调度项目"), folder, false,
                new BrowserPreferences()), _ => throw new Exception("意外冲突"), CancellationToken.None);
            wait(import);
            Check(import.Result.Items.Single().Result == "导入", "调度样本导入失败");
        }
        AddBatch("一");
        AddBatch("二");
        Check(gate.Store.JobHistory(Job.Uncheck).Count == 0 && gate.Store.ListImages().Count == 2,
            "停用任务后仍按数量触发");
        gate.Store.Configure(policy with { Enabled = true });
        AddBatch("三");
        Check(gate.Store.JobHistory(Job.Uncheck).Single().Contains("数量") &&
            gate.Store.ListImages().All(i => i.RelativePath.Contains("按日-")), "阈值未统一调度");
        var duplicate = gate.RunJobAsync(Job.Scan);
        wait(duplicate);
        var batch = duplicate.Result.Batch!;
        string hash = batch.Items.First().Hash;
        gate.Store.DecideGroups(batch.Id, [hash], "已忽略");
        var retention = JobPlan.Default(Job.Ignored) with { Enabled = false, Retention = 1 };
        gate.Store.Configure(retention);
        Check(gate.Store.IgnoredEntries(DateTime.UtcNow.AddDays(2)).Count == 1, "停用后仍在访问时自动清理");
        gate.Store.Configure(retention with { Enabled = true });
        Check(gate.Store.IgnoredEntries(DateTime.UtcNow.AddDays(2)).Count == 0, "忽略期限未同步到访问时清理");
        gate.Store.DecideGroups(batch.Id, [hash], "已处理");
        Check(gate.Store.Clean(JobPlan.Default(Job.Decisions), DateTime.Now.AddDays(100), default) == 1 &&
            gate.Store.Decisions(batch.Id)[hash] == "已处理", "精简后已处理组重新变为待处理");
        Console.WriteLine("PASS  阈值启停、统一执行历史、忽略期限同步与已处理状态保留");
        manager.StopMaintenance();
        var stopped = manager.RunJobAsync(Job.Scan);
        wait(stopped);
        Check(stopped.Result.State == "已取消", "退出后仍接收任务");
        Console.WriteLine("PASS  任务日志与调度状态隔离、历史清理保留待处理引用、退出停止接收");
    }

    private static void CheckBrowserLayout(ResourcePageView browser,Window host)
    {
        Check(!browser.Scroll.Focusable && !browser.Scroll.IsTabStop && browser.Scroll.FocusVisualStyle == null &&
            browser.Cards.Focusable && browser.Cards.FocusVisualStyle == null,
            "文件滚动容器可能抢焦点或显示整圈虚线");
        double Top(FrameworkElement element) => element.TranslatePoint(new System.Windows.Point(),browser).Y;
        var bounds = (Top(browser.Tree), Top(browser.Scroll), browser.Scroll.ActualHeight,
            browser.MoreActions.TranslatePoint(new System.Windows.Point(),browser).X);
        void CheckBounds()
        {
            host.UpdateLayout();
            Check(bounds == (Top(browser.Tree), Top(browser.Scroll), browser.Scroll.ActualHeight,
                browser.MoreActions.TranslatePoint(new System.Windows.Point(),browser).X),
                "筛选挤动了导航树、内容区或工具栏");
        }
        browser.SetResourceType("图片");
        CheckBounds();
        Check(browser.Entries.Any(e => e.Image != null) && browser.Entries.All(e => e.Text == null)
            && browser.FilterTool.ToolTip is string summary && summary.Contains("图片"),"图片筛选结果或提示错误");
        browser.SetFilter("测试标签",true);
        CheckBounds();
        browser.SetFilter("测试标签",false);
        browser.SetResourceType(null);
        CheckBounds();

        var tree = browser.Tree;
        var viewer = (System.Windows.Controls.ScrollViewer)tree.Template.FindName("DirectoryScroll",tree);
        var presenter = (FrameworkElement)viewer.Template.FindName("PART_ScrollContentPresenter",viewer);
        var bar = (System.Windows.Controls.Primitives.ScrollBar)viewer.Template.FindName("PART_HorizontalScrollBar",viewer);
        var label = new System.Windows.Controls.TextBlock { Text = "短名称" };
        var node = new System.Windows.Controls.TreeViewItem { Header = label };
        tree.Items.Insert(0,node);
        try
        {
            host.UpdateLayout();
            double height = presenter.ActualHeight;
            label.Text = new string('长',120);
            host.UpdateLayout();
            Check(bar.IsVisible && viewer.ScrollableWidth > 0 && presenter.ActualHeight == height,"长目录名没有可用的横向滚动条");
            viewer.ScrollToRightEnd();
            host.UpdateLayout();
            Check(viewer.HorizontalOffset > 0,"目录树无法横向滚动");
            label.Text = "短名称";
            host.UpdateLayout();
            Check(!bar.IsVisible && presenter.ActualHeight == height && viewer.HorizontalOffset == 0,
                "横向滚动条消失后视口尺寸或位置错误");
        }
        finally { tree.Items.Remove(node); host.UpdateLayout(); }
        Console.WriteLine("PASS  文件焦点容器、横向滚动预留及筛选布局");
    }

    private static void CheckBrowserRevision(string file, Action<Task> wait)
    {
        var manager = new ResourceManager(Path.GetFullPath("独立子库测试"));
        var store = manager.Store;
        string project = Path.GetFullPath("子库项目");
        store.EnsurePictureFolder("images/图片");
        store.CreateFolder(null,"images","样例");
        var import = manager.ImportAsync(file, directory: "images/样例");
        wait(import);
        var input = Path.GetFullPath("目录测试/图片");
        Directory.CreateDirectory(Path.Combine(input,"插画"));
        File.Copy(file,Path.Combine(input,"插画","分镜.png"));
        ImportBatch Batch(FolderChoice choice, bool ask = false)
        {
            var prefs = new BrowserPreferences(PromptFolderConflict: ask, SilentFolderChoice:choice);
            var task = manager.ImportBatchAsync(new([input],null,"images",false,prefs),
                _ => new Decision(ImportChoice.Skip),default,folderPrompt: _ => FolderChoice.Skip);
            wait(task);
            return task.Result;
        }
        Check(Batch(FolderChoice.Skip).Items.Single().Result == "跳过", "同名目录跳过失效");
        Check(Batch(FolderChoice.Merge,true).Items.Single().Result == "跳过","目录提醒未覆盖静默方式");
        Check(Batch(FolderChoice.Rename).Items.Single().Folder == "图片 (2)/插画", "重命名丢失下级目录");
        Check(Batch(FolderChoice.Merge).Items.Single().Folder == "图片/插画", "同名目录未合并");
        Check(store.Folders(null).Contains("images/默认资源/文档"),"默认资源目录未创建");
        var txt = store.CreateDocument(null,"images/样例","中文Ａ.txt");
        var md = store.CreateDocument(project,"样例","大纲.md");
        File.WriteAllText(store.ResolveDocument(txt),"测试内容");
        Check(ResourceQuery.Matches(txt.Name,"中文a"),"中文混合搜索失败");
        bool refused = false;
        try { store.CreateDocument(null,"images/样例",txt.Name); }
        catch (IOException) { refused = true; }
        Check(refused && File.ReadAllText(store.ResolveDocument(txt)) == "测试内容","文档被覆盖");
        store.Link(project,import.Result.Id,"样例","中文别名");
        store.TransferDocument(md,project,project,"样例",false,"项目大纲.md");
        Check(store.ListDocuments(project).Single().Name == "项目大纲.md" &&
            File.Exists(store.ResolveDocument(md)), "项目改名影响原件");
        store.TransferDocument(txt,null,null,"images",true);
        var duplicate = store.ListDocuments(null).Single(d => d.Directory == "images");
        store.TransferDocument(duplicate,null,null,"images/图片",false,"转移.txt");
        var moved = store.ListDocuments(null).Single(d => d.Name == "转移.txt");
        Check(moved.Directory == "images/图片" && File.ReadAllText(store.ResolveDocument(moved)) == "测试内容",
            "文档复制或移动丢失内容");
        var beforeRemoval = store.ProjectSnapshot(project);
        var local = store.InspectFolder(project,"样例");
        Check(local.Texts.Length == 1 && local.Links.Length == 1,"项目预检遗漏");
        store.RemoveProjectFolder(local);
        Check(store.ListDocuments(project).Count == 0 && File.Exists(store.ResolveDocument(md)) &&
            store.ListImages(project).Count == 0 && store.BinItems().Count == 0,"删除项目子库影响原件或残留引用");
        var removal = store.ProjectChange(beforeRemoval,store.ProjectSnapshot(project))!;
        removal.Apply(false);
        Check(store.ListDocuments(project).Single().Name == "项目大纲.md" && store.ListImages(project).Single().Alias == "中文别名",
            "撤销项目移除未恢复别名");
        removal.Apply(true);
        var plan = store.InspectFolder(null,"images/样例");
        Check(plan.Texts.Length == 2 && plan.Images.Length == 1,"全局预检遗漏");
        wait(manager.TrashAsync(plan.Images,plan));
        var change = store.ArchiveChange(false,plan.Images,plan);
        change.Apply(false);
        Check(File.ReadAllText(store.ResolveDocument(txt)) == "测试内容" && store.ListImages().Any(i => i.Id == import.Result.Id),
            "撤销删除未恢复原文和图片 ID");
        change.Apply(true);
        var bin = store.BinItems();
        Check(bin.Count == 3 && !store.Folders(null).Contains("images/样例"),"子库未完整回收");
        foreach (var item in bin)
            if (item.Text is {} doc) store.RestoreDocument(doc);
            else wait(manager.RestoreAsync(item,false));
        Check(File.ReadAllText(store.ResolveDocument(txt)) == "测试内容" && store.BinItems().Count == 0,"子库还原失败");
    }

    private static void CheckUncheck(string source, Action<Task> wait)
    {
        var origin = new DateTime(2024, 12, 30, 12, 0, 0);
        string Group(DateTime now) => ResourceStore.Bucket(origin, now, false);
        Check(Group(origin.AddDays(1).AddTicks(-1)) == "" && Group(origin.AddDays(1)) == "按日-2024-12-30" &&
            Group(origin.AddDays(7)) == "按周-2025-W01" && Group(origin.AddDays(30)) == "按月-2024-12" &&
            Group(origin.AddYears(1)) == "按年-2024", "时间边界或 ISO 跨年周错误");
        var manager = new ResourceManager(Path.GetFullPath("批次整理库"));
        var store = manager.Store;
        var input = Directory.CreateDirectory("待整理/场景").FullName;
        File.Copy(source, Path.Combine(input, "远山.png"));
        string project = Path.GetFullPath("批次整理项目");
        ImportBatch Import(string folder, string? destination = null)
        {
            var task = manager.ImportBatchAsync(new([input], project, folder, false, new BrowserPreferences(), destination),
                _ => throw new Exception("意外冲突"), CancellationToken.None);
            wait(task);
            Check(task.Result.Items.Single().Result == "导入", "整理样本未入库 " + task.Result.Items.Single().Detail);
            return task.Result;
        }
        var a = Import("第一章");
        var b = Import("第二章");
        var manual = Import("手动", "images/用户目录");
        Check(File.Exists(Path.Combine(manager.Root, ".conceptcanvas", "resources.db")) &&
            Directory.Exists(Path.Combine(manager.Root, ".conceptcanvas", "Uncheck")), "系统目录未隔离");
        try { store.CreateFolder(null, "images", "unCHECK"); throw new Exception("允许创建托管目录"); }
        catch (IOException) { }
        ImageResource Read(ImportBatch batch) => store.Find(Guid.Parse(batch.Items.Single().Resource))!;
        string custom = Read(manual).RelativePath;
        var first = Read(a);
        var second = Read(b);
        store.Annotate(null, first, Annotation.Parse("场景", "全局备注"));
        var entry = store.ListImages(project).Single(i => i.Id == first.Id);
        store.Annotate(project, entry, Annotation.Parse("标签", "项目备注"));
        string userFile = Path.Combine(Path.GetDirectoryName(LibraryRoot.ImageFile(manager.Root, first.RelativePath))!, "手动保留.txt");
        File.WriteAllText(userFile, "不要移动");
        var created = DateTime.ParseExact(b.Created, "yyyy-MM-dd HH:mm:ss", System.Globalization.CultureInfo.InvariantCulture);
        ResourceStore.OrganizeResult Run(DateTime now, string reason = "手动", int limit = 50) =>
            store.Organize(now, reason, CancellationToken.None, limit);
        using var db = new Sqlite(LibraryRoot.Index(manager.Root));
        db.Run("DROP TABLE UncheckItems");
        db.Run("DROP TABLE UncheckFolders");
        Check(Run(created).Pending == 2 && Run(created, "数量", 3).Moved == 0, "旧批次识别或用户目录隔离失败");
        Check(Run(created, "数量", 2).Moved == 2 && Run(created).Moved == 0, "提前归并或重复执行错误");
        Check(Read(a).RelativePath.Contains("按日-") && Read(a).RelativePath.Contains("场景") &&
            Read(a).Caption != Read(b).Caption && store.ListImages(project).All(i => i.Caption == "远山.png") &&
            File.Exists(userFile) && Read(manual).RelativePath == custom &&
            store.Catalog(null).Get(first.Id, null).Note == "全局备注" &&
            store.Catalog(project).Get(entry.Id, entry.Folder).Note == "项目备注" &&
            store.ReadItems(a.Id).SequenceEqual(a.Items), "层级、引用、历史或同名隔离错误");
        Console.WriteLine("PASS  Uncheck 时间边界、跨年周、历史兼容、提前整理、同名编号及引用隔离");
        var week = created.AddDays(8);
        string blocker = Path.Combine(LibraryRoot.Staging(manager.Root), ResourceStore.Bucket(created, week, false));
        Directory.CreateDirectory(blocker);
        Check(Run(week).Errors.Count == 2 && !Directory.EnumerateFileSystemEntries(blocker).Any(), "占用用户目录");
        Directory.Delete(blocker, false);
        string old = Read(a).RelativePath;
        db.Run("CREATE TRIGGER StopOrganize BEFORE UPDATE ON UncheckItems WHEN OLD.Id='" + first.Id.ToString("N") +
            "' BEGIN SELECT RAISE(ABORT,'模拟失败'); END");
        var partial = Run(week);
        Check(partial.Errors.Count == 1 && partial.Moved == 1 && Read(a).RelativePath == old &&
            File.Exists(LibraryRoot.ImageFile(manager.Root, old)), "单项整理失败影响其他资源或未回滚");
        db.Run("DROP TRIGGER StopOrganize");
        Check(Run(week, "每日").Moved == 1 && Run(week, "每日").Moved == 0, "每日补跑错误");
        var archived = Read(b);
        store.Transfer(null, null, Path.GetDirectoryName(archived.RelativePath)!.Replace('\\','/'), "images", archived, false);
        var relocated = Read(b);
        try
        {
            store.Transfer(null, null, "images","images/Uncheck",relocated,false);
            throw new Exception("允许移入待整理");
        }
        catch (IOException) { }
        Check(Read(b) == relocated, "移入拦截改变了原资源");
        Check(db.Run("SELECT 1 FROM UncheckItems WHERE Id=?", second.Id.ToString("N")) == null,
            "已手动归档的资源仍被托管");
        Check(Run(created.AddDays(31)).Moved == 1 && Read(a).RelativePath.Contains("按月-") &&
            Run(created.AddYears(1)).Moved == 1 && Read(a).RelativePath.Contains("按年-") && Read(b) == relocated &&
            Read(manual).RelativePath == custom && File.Exists(userFile), "按原时间升级或归档隔离错误");
        wait(new ResourceManager(manager.Root).Cache.GetAsync(first.Id, 128));
        Check(store.BinItems(true).Count == 0, "整理遗留异常图片");
        Console.WriteLine("PASS  Uncheck 非托管目录保护、事务失败回滚、归档退出、逐级整理与冷读");
    }

    private static void CheckRepair(string source, Action<Task> wait)
    {
        var manager = new ResourceManager(Path.GetFullPath("异常修复图库"));
        var store = manager.Store;
        ImageResource Add()
        {
            var task = manager.ImportAsync(source, true);
            wait(task);
            return task.Result;
        }
        var image = Add();
        var copy = Add();
        string path = Path.Combine(manager.Root, image.RelativePath);
        string other = Path.Combine(manager.Root, copy.RelativePath);
        string folder = Directory.CreateDirectory(Path.Combine(manager.Root, "images", "手动移动")).FullName;
        string moved = Path.Combine(folder, Path.GetFileName(path));
        string project = Path.GetFullPath("修复引用项目");
        store.Link(project, image.Id, "人物", "保留别名");
        File.Move(path, moved);
        var target = store.BinItems(true).Single(i => i.Repair != null).Repair!;
        Check(target.Sources.Count == 2 && target.Sources.Contains(moved) && target.Sources.Contains(other), "遗漏修复候选");
        var dialog = new RepairWindow(manager, target) { Opacity = 0 };
        Check(!dialog.Confirm.IsEnabled, "未选择候选就允许写入");
        dialog.Sources.SelectedItem = moved;
        var timeout = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromSeconds(6) };
        timeout.Tick += (_, _) => dialog.Close();
        dialog.Loaded += (_, _) => dialog.Confirm.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Button.ClickEvent));
        timeout.Start();
        var success = dialog.ShowDialog();
        timeout.Stop();
        Check(success == true && !File.Exists(path) && File.Exists(moved) && store.BinItems(true).Count == 0 &&
            store.ListImages(project).Single().Alias == "保留别名", "原图重连失败 · " + dialog.Status.Text);
        wait(new ResourceManager(manager.Root).Cache.GetAsync(image.Id, 128));
        try { store.Repair(target, source); throw new Exception("过期索引仍能写入"); }
        catch (IOException) { }
        Console.WriteLine("PASS  多来源匹配、确认窗口、原 ID 路径重连、过时索引保护与冷读");
        File.WriteAllText(moved, "损坏图像");
        target = store.BinItems(true).Single(i => i.Repair != null).Repair!;
        File.WriteAllText(moved, "之后的修改");
        try { store.Repair(target, other); throw new Exception("覆盖了复查前的修改"); }
        catch (IOException) { Check(File.ReadAllText(moved) == "之后的修改", "外部修改丢失"); }
        target = store.BinItems(true).Single(i => i.Repair != null).Repair!;
        string wrong = Path.GetFullPath("另一张.png");
        using (var output = File.Create(wrong))
        {
            var encoder = new PngBitmapEncoder();
            encoder.Frames.Add(BitmapFrame.Create(BitmapSource.Create(2, 1, 96, 96,
                System.Windows.Media.PixelFormats.Bgr32, null, new byte[8], 8)));
            encoder.Save(output);
        }
        try { store.Repair(target, wrong); throw new Exception("接受了错误图片"); }
        catch (IOException) { Check(File.ReadAllText(moved) == "之后的修改", "错误来源触发写入"); }
        wait(manager.RepairAsync(target, other));
        string preserved = Directory.GetFiles(Path.Combine(LibraryRoot.Metadata(manager.Root), "RepairBackups")).Single();
        Check(File.ReadAllText(preserved) == "之后的修改" && File.ReadAllBytes(moved).SequenceEqual(File.ReadAllBytes(source)) &&
            File.Exists(other) && store.BinItems(true).Count == 0, "修复前内容未保留或修复不完整");
        Console.WriteLine("PASS  错误来源与目标变化拦截、异常原件留存和内容修复");
        wait(manager.TrashAsync(store.PlanTrash([copy])));
        var backup = store.BinItems().Single();
        string backupFile = Path.Combine(LibraryRoot.Bin(manager.Root), backup.Leaf);
        File.Move(backupFile, backupFile + ".tmp");
        var bin = new RecycleWindow(manager) { Opacity = 0 };
        bin.Show();
        wait(bin.Pending);
        bin.Audit.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Button.ClickEvent));
        wait(bin.Pending);
        bin.Entries.SelectedItem = bin.Entries.Items.Cast<ResourceStore.BinItem>().Single(i => i.Repair != null);
        Check(bin.Fix.IsVisible && !bin.Swap.IsEnabled, "异常备份未提供修复入口");
        target = ((ResourceStore.BinItem)bin.Entries.SelectedItem).Repair!;
        bin.Close();
        wait(manager.RepairAsync(target, source));
        Check(store.IsDeleted(copy.Id) && File.Exists(backupFile) && File.Exists(backupFile + ".tmp"),
            "修复备份意外恢复已删除图片或清理未知文件");
        File.WriteAllText(backupFile, "损坏备份");
        target = store.BinItems(true).Single(i => i.Repair != null).Repair!;
        wait(manager.RepairAsync(target, moved));
        wait(manager.RestoreAsync(store.BinItems().Single(), false));
        Check(store.Find(copy.Id) != null && File.ReadAllBytes(other).SequenceEqual(File.ReadAllBytes(source)),
            "修复后的备份无法恢复");
        File.Move(other, Path.GetFullPath("移出图库.png"));
        target = store.BinItems(true).Single(i => i.Repair != null).Repair!;
        wait(manager.RepairAsync(target, source));
        Check(File.ReadAllBytes(other).SequenceEqual(File.ReadAllBytes(source)) && File.Exists(source), "缺失原图未补回");
        Console.WriteLine("PASS  回收站修复入口、缺失与异常备份、原图补回、修复后重连和未知文件保留");
    }

    private static void CheckTrash(string file, Action<Task> wait)
    {
        var manager = new ResourceManager(Path.GetFullPath("删除测试库"));
        var store = manager.Store;
        ImageResource Add()
        {
            var task = manager.ImportAsync(file, true);
            wait(task);
            return task.Result;
        }
        var original = Add();
        var alias = Add();
        var scan = manager.ScanAsync(null, "", CancellationToken.None);
        wait(scan);
        var batch = scan.Result.Id;
        wait(manager.MergeAsync(batch, original.Checksum, store.MergeOptions(batch, original.Checksum), original.Id));
        var second = Add();
        var stale = store.PlanTrash([second, original]);
        string project = Path.GetFullPath("原图引用项目");
        store.Link(project, original.Id, "场景", "远山");
        store.Annotate(project, original with { Folder = "场景" }, Annotation.Parse("风景", "保留备注"));
        store.Annotate(null, original, Annotation.Parse("全局", "共享"));
        var pic = new CanvasImage { ResourceId = alias.Id, Width = 160, Height = 120 };
        string canvas = Path.GetFullPath("未打开的画布.ccanvas");
        var cid = Guid.NewGuid();
        CanvasFile.Write(canvas, [pic], [], 0, 0, 1, canvasId: cid);
        store.Index(cid, canvas, [pic], false);
        var bytes = File.ReadAllBytes(canvas);
        try { store.Trash(stale); throw new Exception("未拦截过时的引用清单"); }
        catch (IOException)
        {
            Check(store.ListImages().Count == 2 && File.Exists(Path.Combine(manager.Root, second.RelativePath)) &&
                store.BinItems().Count == 1, "多选删除回滚失败");
        }
        var plans = store.PlanTrash([second, original]);
        Check(plans[1].References.Length == 3 && plans[1].Detail.Contains("远山") &&
            plans[1].Detail.Contains(canvas) && plans[1].Detail.Contains(alias.Id.ToString("N")), "已知引用缺失");
        var confirm = new TrashWindow(plans) { Opacity = 0 };
        confirm.Show();
        Check(confirm.Items.Items.Count == 2, "确认窗口缺少原图");
        confirm.Close();
        Check(store.Find(original.Id) == original, "关闭确认窗口误删资源");
        wait(manager.Cache.GetAsync(alias.Id, 128));
        wait(manager.TrashAsync(plans));
        Check(store.IsDeleted(alias.Id) && store.ListImages().Count == 0 && store.ListImages(project).Count == 0 &&
            store.Find(original.Id) == null, "删除后仍显示原图");
        string occupied = Path.Combine(manager.Root, original.RelativePath);
        File.Copy(file, occupied);
        try { wait(manager.Cache.GetAsync(alias.Id, 128)); throw new Exception("旧 ID 仍能访问已删除图片"); }
        catch (FileNotFoundException) { }
        try { wait(manager.Cache.GetAsync(original.Id, 128)); throw new Exception("错误重建了删除的原图索引"); }
        catch (FileNotFoundException) { }
        var cold = new ResourceManager(manager.Root);
        var bin = new RecycleWindow(cold) { Opacity = 0 };
        bin.Show();
        wait(bin.Pending);
        bin.Entries.SelectedItem = bin.Entries.Items.Cast<ResourceStore.BinItem>().Single(i => i.Original!.Id == original.Id);
        Check(!bin.Copy.IsEnabled && bin.Swap.IsEnabled, "已删除原图错误地允许按副本恢复");
        bin.Swap.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Button.ClickEvent));
        wait(bin.Pending);
        bin.Close();
        var linked = store.ListImages(project).Single();
        Check(linked.Id == original.Id && linked.Alias == "远山" && linked.RelativePath != original.RelativePath &&
            File.Exists(occupied) && store.Find(alias.Id)!.Id == original.Id &&
            store.Catalog(project).Get(original.Id, "场景").Note == "保留备注" &&
            store.Catalog(null).Get(original.Id, null).Note == "共享" && File.ReadAllBytes(canvas).SequenceEqual(bytes),
            "恢复后路径、别名、属性或旧画布异常");
        wait(cold.Cache.GetAsync(alias.Id, 128));
        var other = store.BinItems().Single(i => i.Deleted);
        wait(cold.RestoreAsync(other, false));
        Check(store.ListImages().Select(i => i.Caption).Distinct().Count() == 2 &&
            store.Find(second.Id)!.RelativePath == second.RelativePath, "原路径或显示名称冲突处理失败");
        Console.WriteLine("PASS  批量删除、过期引用拦截、回滚、旧 ID 隔离、重启恢复、项目属性与离线画布重连");
    }

    private static void CheckMerge(string source, Action<Task> wait)
    {
        var manager = new ResourceManager(Path.GetFullPath("合并图库"));
        var store = manager.Store;
        ImageResource Copy()
        {
            var task = manager.ImportAsync(source, true);
            wait(task);
            return task.Result;
        }
        ImportBatch Scan()
        {
            var task = manager.ScanAsync(null, "", CancellationToken.None);
            wait(task);
            return task.Result;
        }
        var a = Copy();
        var b = Copy();
        var c = Copy();
        string hash = a.Checksum, project = Path.GetFullPath("合并测试项目");
        var pic = new CanvasImage { ResourceId = b.Id, Width = 160, Height = 120 };
        string path = Path.GetFullPath("离线合并.ccanvas");
        CanvasFile.Write(path, [pic], [], 0, 0, 1, canvasId: Guid.NewGuid());
        var before = File.ReadAllBytes(path);
        store.Link(project, b.Id, "人物", "副本别名");
        store.Annotate(project, b with { Folder = "人物" }, Annotation.Parse("人物", "项目说明"));
        store.Link(project, a.Id, "人物");
        string batch = Scan().Id;
        void Reject()
        {
            try { store.Merge(batch, hash, store.MergeOptions(batch, hash), a.Id); throw new Exception("合并应失败"); }
            catch (IOException) { Check(store.ListImages().Count == 3 && store.ListImages().All(i =>
                File.Exists(Path.Combine(manager.Root, i.RelativePath))), "合并回滚失败"); }
        }
        Reject();
        store.Unlink(project, a.Id, "人物");
        store.Annotate(null, c, Annotation.Parse("测试", ""));
        Reject();
        store.Annotate(null, c, Annotation.Empty);
        var options = store.MergeOptions(batch, hash);

        using var db = new Sqlite(LibraryRoot.Index(manager.Root));
        db.Run("CREATE TRIGGER FailMerge BEFORE INSERT ON DuplicateDecisions BEGIN SELECT RAISE(ABORT,'模拟合并失败'); END");
        Reject();
        db.Run("DROP TRIGGER FailMerge");
        var window = new MergeWindow(manager, batch, hash, options) { Opacity = 0 };
        Check(!window.Confirm.IsEnabled, "未选择保留项就允许合并");
        window.Choices.SelectedItem = options.Single(o => o.Image.Id == a.Id);
        Check(window.Confirm.IsEnabled, "无法指定保留项");
        var timeout = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromSeconds(6) };
        timeout.Tick += (_, _) => window.Close();
        window.Loaded += (_, _) => window.Confirm.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Button.ClickEvent));
        timeout.Start();
        bool? merged = window.ShowDialog();
        timeout.Stop();
        Check(merged == true, "确认合并失败：" + window.Status.Text);
        var linked = store.ListImages(project).Single();
        Check(linked.Id == a.Id && linked.Alias == "副本别名" && store.Catalog(project).Get(a.Id, "人物").Note == "项目说明" &&
            store.ListImages().Single().Id == a.Id && store.Find(b.Id)!.Id == a.Id &&
            Directory.GetFiles(LibraryRoot.Bin(manager.Root)).Length == 2, "迁移引用或归档失败");
        var next = Copy();
        batch = Scan().Id;
        wait(manager.MergeAsync(batch, hash, store.MergeOptions(batch, hash), next.Id));
        var cold = new ResourceManager(manager.Root);
        var offline = (CanvasImage)CanvasFile.Read(path).Elements.Single();
        var thumbnail = cold.Cache.GetAsync(offline.ResourceId, 128);
        wait(thumbnail);
        cold.Store.Index(Guid.NewGuid(), path, [offline], true);
        Check(offline.ResourceId == b.Id && cold.Store.Find(b.Id)!.Id == next.Id &&
            db.Run("SELECT ResourceId FROM Refs") == next.Id.ToString("N") && File.ReadAllBytes(path).SequenceEqual(before),
            "离线画布旧 ID 转发或重建索引失败");
        string replace = Path.Combine(Directory.CreateDirectory("替换合并图片").FullName, next.Name);
        using (var output = File.Create(replace))
        {
            var encoder = new PngBitmapEncoder();
            encoder.Frames.Add(BitmapFrame.Create(BitmapSource.Create(3, 1, 96, 96,
                System.Windows.Media.PixelFormats.Bgr32, null, new byte[12], 12)));
            encoder.Save(output);
        }
        var change = cold.ImportBatchAsync(new([replace], null, "images", false, new BrowserPreferences()),
            _ => new(ImportChoice.Replace), CancellationToken.None);
        wait(change);
        var refreshed = cold.Cache.GetAsync(b.Id, 128);
        wait(refreshed);
        Check(change.Result.Items.Single().Result == "替换" && refreshed.Result.PixelWidth == 3, "旧 ID 缓存未刷新");
        Console.WriteLine("PASS  保留项替换后转发 ID 缓存刷新");
        CheckRecycle(cold, b.Id, next, thumbnail.Result.PixelWidth, wait);
        Console.WriteLine("PASS  合并选择、项目冲突、属性保护、故障回滚、连续转发与离线画布冷读");
    }

    private static void CheckRecycle(ResourceManager manager, Guid forwarded, ImageResource next, int previewWidth, Action<Task> wait)
    {
        var store = manager.Store;
        var previousVersion = store.BinItems().Single(i => i.Current != null);
        var inUse = store.Find(next.Id)!;
        wait(manager.TrashAsync(store.PlanTrash([inUse])));
        var deletedGroup = store.BinItems().Where(i => i.Original?.Id == next.Id).ToList();
        Check(deletedGroup.Count == 2 && deletedGroup.Single(i => i.ArchivedVersion).Leaf == previousVersion.Leaf,
            "旧版误标成已删除原图");
        try { store.Restore(previousVersion, false); throw new Exception("过时的旧版覆盖了删除记录"); }
        catch (IOException) { }
        wait(manager.RestoreAsync(deletedGroup.Single(i => i.Deleted), false));
        Check(store.Find(forwarded) == inUse, "恢复没有连接到删除前的实际版本");
        Console.WriteLine("PASS  同 ID 多版本区分、过时恢复拒绝和原图重连");
        var entries = store.BinItems(true);
        Check(entries.Count == 4 && entries.All(e => e.Problem == ""), "回收站初次核验失败");
        var version = entries.Single(e => e.Current != null);
        string backup = Path.Combine(LibraryRoot.Bin(manager.Root), version.Leaf);
        string live = Path.Combine(manager.Root, version.Current!.RelativePath);
        byte[] oldBytes = File.ReadAllBytes(backup), currentBytes = File.ReadAllBytes(live);
        void Reject()
        {
            try { store.Restore(version, false); throw new Exception("应拒绝无效恢复"); }
            catch (Exception ex) when (ex is IOException or NotSupportedException)
            {
                Check(File.ReadAllBytes(live).SequenceEqual(currentBytes) && File.Exists(backup) &&
                    store.Find(next.Id) == version.Current, "恢复失败后损坏原图");
            }
        }
        File.WriteAllBytes(backup, currentBytes);
        Check(store.BinItems(true).Count(e => e.Problem != "") == 1, "备份内容变更未识别");
        Reject();
        File.WriteAllBytes(backup, oldBytes);
        using var db = new Sqlite(LibraryRoot.Index(manager.Root));
        db.Run("CREATE TRIGGER FailRestore BEFORE DELETE ON OldImages BEGIN SELECT RAISE(ABORT,'模拟失败'); END");
        Reject();
        db.Run("DROP TRIGGER FailRestore");
        Check(store.BinItems(true).All(e => e.Problem == "") && File.ReadAllBytes(backup).SequenceEqual(oldBytes),
            "恢复失败后未还原备份");
        string occupied = Path.Combine(manager.Root, next.RelativePath);
        File.WriteAllText(occupied, "不可覆盖");
        var restore = manager.RestoreAsync(version, false);
        wait(restore);
        var read = manager.Cache.GetAsync(forwarded, 128);
        wait(read);
        Check(restore.Result.Id == next.Id && restore.Result.Width == next.Width &&
            File.ReadAllBytes(Path.Combine(manager.Root, restore.Result.RelativePath)).SequenceEqual(oldBytes), "旧版字节或 ID 不一致");
        Check(read.Result.PixelWidth == previewWidth, "转发 ID 的缩略图未刷新");
        Check(File.ReadAllText(occupied) == "不可覆盖", "占用文件被覆盖");
        Check(store.BinItems().Single(i => i.Current != null).Original!.Width == 3, "现版未归档");
        try { store.Restore(version, true); throw new Exception("旧快照重复恢复"); } catch (IOException) { }
        Console.WriteLine("PASS  版本恢复、现版留存、路径冲突、旧记录拒绝、损坏保护与移动后回滚");
        var window = new RecycleWindow(manager, versions: true) { Opacity = 0 };
        window.Show();
        wait(window.Pending);
        window.Entries.SelectedItem = window.Entries.Items.Cast<ResourceStore.BinItem>()
            .Single(e => e.Original!.Id == forwarded);
        Check(window.Copy.IsEnabled && !window.Swap.IsEnabled, "合并副本允许覆盖保留项");
        window.Copy.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Button.ClickEvent));
        wait(window.Pending);
        Check(window.Entries.Items.Count == 3 && store.Find(forwarded)!.Id == next.Id &&
            store.ListImages().Select(i => i.Caption).Distinct().Count() == 2, "恢复副本影响了转发或重名");
        string orphan = Path.Combine(LibraryRoot.Bin(manager.Root), "未登记.png");
        File.WriteAllBytes(orphan, oldBytes);
        string missing = Path.Combine(LibraryRoot.Bin(manager.Root), store.BinItems().First().Leaf);
        File.Move(missing, missing + ".tmp");
        window.Audit.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Button.ClickEvent));
        wait(window.Pending);
        Check(window.Entries.Items.Cast<ResourceStore.BinItem>().Count(i => i.Problem != "") == 4 &&
            File.Exists(orphan) && File.Exists(occupied), "孤立文件或缺失备份核对错误");
        window.Close();
        Console.WriteLine("PASS  回收站窗口、合并副本独立恢复、重名编号及中断后异常检查");
    }

    private static void CheckImportPlanning(string root,string source)
    {
        var planner = new ConceptCanvas.ResourceImport.ImportPlanner(root,
            project => project == null ? ["images/素材"] : []);
        var settings = new BrowserPreferences(SilentFolderChoice:FolderChoice.Rename);
        var plan = new ImportPlan([source],null,"images",false,settings);
        var batch = new ImportBatch("plan","","");
        planner.Prepare(plan,batch,"images/Uncheck/demo",null,null,CancellationToken.None);
        Check(batch.Items.Count==4 && batch.Items.All(i => i.Folder.Split('/')[0]=="素材 (2)") &&
            batch.Items.Any(i => i.EmptyFolder && i.Folder=="素材 (2)/空目录"),"规划时未统一映射同名目录及空子目录");
        var skipped = new ImportBatch("skip","","");
        int prompts=0;
        planner.Prepare(plan with {Settings=settings with {PromptFolderConflict=true}},skipped,
            "images/Uncheck/demo",null,_=>{ prompts++; return FolderChoice.Skip; },CancellationToken.None);
        Check(prompts==1 && skipped.Items.All(i=>i.Result=="跳过") && !Directory.Exists(root),
            "导入规划重复询问、漏掉子项或提前写入目标库");
        Console.WriteLine("PASS  导入规划独立运行，重命名和跳过覆盖整个子树，未创建目标库");
    }

    internal static void CheckGeneralImports(string root,Action<Task> wait)
    {
        var manager = new ResourceManager(Path.Combine(root,"库"));
        var store = manager.Store;
        string source = Directory.CreateDirectory(Path.Combine(root,"素材")).FullName;
        Directory.CreateDirectory(Path.Combine(source,"空目录"));
        string file = Path.Combine(source,"资料.bin");
        File.WriteAllBytes(file,[0,1,255]);
        File.WriteAllText(Path.Combine(source,"无后缀"),"");
        File.WriteAllText(Path.Combine(source,"大纲.md"),"第一章");
        CheckImportPlanning(Path.Combine(root,"规划只读测试"),source);
        var plan = new ImportPlan([source],null,"images",false,new());
        ImportBatch Run(ImportPlan next,ImportItem[]? retry=null)
        {
            var task = manager.ImportBatchAsync(next,c=>new(ImportChoice.Skip),default,retryItems:retry);
            wait(task);
            return task.Result;
        }
        void Replay(ImportBatch batch,bool redo)
        {
            foreach (var change in redo ? batch.Changes.AsEnumerable() : batch.Changes.AsEnumerable().Reverse())
                change.Apply(redo);
        }

        var first = Run(plan);
        Check(first.Items.Count==4 && first.State=="完成" && store.ListDocuments(null).Count==3 &&
            store.Folders(null).Contains("images/素材/空目录"),"混合目录导入缺少空目录或无后缀文件");
        Replay(first,false);
        Check(store.ListDocuments(null).Count==0 && !store.Folders(null).Contains("images/素材"),"整批撤销残留文件");
        Replay(first,true);
        var doc=store.ListDocuments(null).Single(d=>d.Name=="资料.bin");
        string target=store.ResolveDocument(doc);
        Check(File.ReadAllBytes(target).SequenceEqual(new byte[]{0,1,255}),"二进制还原不一致");
        File.WriteAllText(file,"新版本");
        var replacement=Run(plan with {Paths=[file],Folder=doc.Directory,OnName=ImportChoice.Replace});
        Check(replacement.Items.Single().Result=="替换" && File.ReadAllText(target)=="新版本","普通文件替换失败");
        Replay(replacement,false);
        Check(File.ReadAllBytes(target).Length==3,"无法恢复替换前的内容");
        Replay(replacement,true);
        string project=Path.Combine(root,"项目");
        string alias=Path.Combine(root,"别名.bin");
        File.Copy(file,alias);
        var linked=Run(plan with {Paths=[alias],Project=project,Folder="场景",Automatic=true,
            Settings=new BrowserPreferences(DuplicateMode:2)});
        Check(linked.Items.Single().Result=="复用" && store.ListDocuments(project).Single().Name=="别名.bin",
            "项目复用没有建立别名");
        Replay(linked,false);
        Check(store.ListDocuments(project).Count==0 && File.Exists(target),"撤销引用误删原件");
        Replay(linked,true);
        var missing=Path.Combine(root,"补录.dat");
        var partial=Run(plan with {Paths=[missing,alias],Automatic=true,Settings=new BrowserPreferences(Routes:"其他=素材")});
        Check(partial.State=="部分失败" && store.ListDocuments(null).Any(d=>d.Relative=="images/素材/别名.bin"),
            "定向导入或部分失败状态不正确");
        var rows=store.ReadItems(partial.Id);
        File.WriteAllText(missing,"补录");
        var retried=Run(rows[0].Retry!,[rows.Single(i=>i.Result=="失败") with {Result="未执行"}]);
        Check(retried.Items.Single().Result=="导入" && store.ListDocuments(null).Count==5,"重试遗漏失败项或重复导入成功项");
        var mixed=Run(plan with {Automatic=true,Settings=new BrowserPreferences(Routes:"其他=素材")});
        Check(mixed.Items.All(i=>i.Destination!=null && LibraryRoot.Reserved(i.Destination)) &&
            mixed.Items.Select(i=>i.Destination).Distinct().Count()==1,"多种定向规则拆散混合目录");
        store.EnsurePictureFolder("images/默认资源/图片");
        var folder=store.InspectFolder(null,"images/默认资源/图片");
        store.Trash(folder.Images,folder);
        store.EnsurePictureFolder("images/默认资源/图片");
        Check(!store.Folders(null).Contains("images/默认资源/图片"),"删除图片目录后被强制重建");
        var interrupted = plan with {Paths=[file,file,alias],Folder="images/取消测试"};
        var task=manager.ImportBatchAsync(interrupted,_=>new(ImportChoice.Cancel),default);
        wait(task);
        var saved=store.ReadItems(task.Result.Id);
        Check(task.Result.State=="已取消" && saved[0].Result=="导入" && saved.Skip(1).All(i=>i.Result=="未执行"),
            "取消操作没有保留已完成项或错误记录未执行项");
        var remaining=saved.Skip(1).ToArray();
        var resumed=Run(saved[0].Retry!,remaining);
        Check(resumed.Items.Count==2 && resumed.Items[0].Result=="跳过" && resumed.Items[1].Result=="导入" &&
            store.ListDocuments(null).Count(d=>d.Directory=="images/取消测试")==2,"继续批次重复导入或遗漏文件");
        using var pause=new ManualResetEventSlim(false);
        using var cancel=new CancellationTokenSource();
        var paused=manager.ImportBatchAsync(interrupted,_=>new(ImportChoice.Skip),cancel.Token,
            progress:_=>cancel.Cancel(),pause:pause);
        wait(paused);
        Check(paused.Result.State=="已取消" && paused.Result.Items.All(i=>i.Result=="未执行"),
            "等待暂停时未响应取消");
        Console.WriteLine("PASS  混合目录、普通文件替换、别名复用、定向、暂停取消、继续、重试及批次撤销重做");
    }

    private static void CheckImports(string source, Action<Task> wait)
    {
        var manager = new ResourceManager(Path.GetFullPath("批次图库"));
        var store = manager.Store;
        string folder = Directory.CreateDirectory(Path.GetFullPath("导入样本")).FullName;
        string child = Directory.CreateDirectory(Path.Combine(folder, "子目录")).FullName;
        string a = Path.Combine(folder, "港口.png"), b = Path.Combine(child, "别名.png");
        File.Copy(source, a);
        File.Copy(source, b);
        File.WriteAllText(Path.Combine(child, "损坏.png"), "invalid");
        File.WriteAllText(Path.Combine(folder, "说明.txt"), "保留普通文件");
        var prefs = new BrowserPreferences();
        ImportBatch Import(ImportPlan plan, Func<ImportConflict, Decision>? decide = null)
        {
            var task = manager.ImportBatchAsync(plan, decide ?? (_ => throw new Exception("意外冲突")), CancellationToken.None);
            wait(task);
            return task.Result;
        }
        var first = Import(new([folder], null, "images", false, prefs));
        Check(first.Items.Count == 4 && first.Items.Count(i => i.Result == "导入") == 3 &&
            first.Items.Count(i => i.Result == "失败") == 1 && first.Items.Count(i => i.Match != "") == 1 &&
            store.ListImages().Any(i => i.RelativePath.Contains("子目录")), "层级、异名重复或失败统计错误");
        var flatten = Import(new([folder], null, "images/平铺", true, prefs));
        Check(flatten.Items.Count(i => i.Result == "导入") == 3 &&
            store.ListImages().Count(i => Path.GetDirectoryName(i.RelativePath) == Path.Combine("images","平铺")) == 2, "目录未展平");
        var auto = Import(new([a], null, "images", false, prefs with { DuplicateMode = 2 }));
        Check(auto.Items.Single().Result == "导入", "多候选不应自动合并");
        var recursive = Import(new([b], null, "images/导入样本", false, prefs with { GlobalDeep = true, GlobalContent = true }));
        Check(recursive.Items.Single().Result == "导入", "其他目录的同名或同内容文件不应阻止导入");
        Check(first.State=="部分失败" && store.ListDocuments(null).Count(d=>d.Name=="说明.txt")==2,
            "混合导入遗漏文件或失败状态");
        var rename = Import(new([a,a], null, "images", false, prefs), c => new(ImportChoice.Rename, c.Suggested, true));
        Check(rename.Items.All(i => i.Result == "导入") && store.ListImages().Any(i => i.Name == "港口 (3).png"), "批量自动编号失败");
        var cancel = Import(new([b,a,a], null, "images", false, prefs), _ => new(ImportChoice.Cancel));
        Check(cancel.State == "已取消" && cancel.Items[0].Result == "导入" &&
            store.ReadItems(store.History().First().Id).Count(i => i.Result == "未执行") == 2, "取消批次丢失进度");
        Console.WriteLine("PASS  目录保留与展平、批次历史、静默重复、目录独立、自动编号及取消");

        var old = store.ListImages().Single(i => i.Name == "港口.png" && Path.GetDirectoryName(i.RelativePath) == "images");
        string project = Path.GetFullPath("导入项目");
        store.Link(project, old.Id);
        store.Annotate(project, old, Annotation.Parse("地标", "仅项目可见"));
        var before = manager.Cache.GetAsync(old.Id, 128);
        wait(before);
        var picture = BitmapSource.Create(2, 1, 96, 96, System.Windows.Media.PixelFormats.Bgr32, null, new byte[8], 8);
        string replacement = Path.Combine(child, "港口.png");
        using (var output = File.Create(replacement))
        {
            var encoder = new PngBitmapEncoder();
            encoder.Frames.Add(BitmapFrame.Create(picture));
            encoder.Save(output);
        }
        var projectBatch = Import(new([replacement], project, "", false, prefs), _ => new(ImportChoice.Replace));
        var link = store.ListImages(project).Single();
        Check(projectBatch.Items.Single().Result == "替换" && link.Id != old.Id && link.RelativePath.Contains("Uncheck") &&
            store.Find(old.Id)!.Checksum == old.Checksum && store.Catalog(project).Get(link.Id, "").Note == "仅项目可见",
            "项目替换更改原图或丢失附加信息");
        var replacePlan = new ImportPlan([replacement], null, "images", false, prefs);
        using (var db = new Sqlite(LibraryRoot.Index(manager.Root)))
        {
            db.Run("CREATE TRIGGER StopReplace BEFORE UPDATE ON Resources BEGIN SELECT RAISE(ABORT,'模拟失败'); END");
            var failed = Import(replacePlan, _ => new(ImportChoice.Replace));
            Check(failed.Items.Single().Result == "失败" && File.Exists(Path.Combine(manager.Root, old.RelativePath)) &&
                store.Find(old.Id)!.Checksum == old.Checksum, "替换失败后未保留旧文件");
            db.Run("DROP TRIGGER StopReplace");
        }
        var replaced = Import(replacePlan, _ => new(ImportChoice.Replace));
        var current = manager.Cache.GetAsync(old.Id, 128);
        wait(current);
        Check(replaced.Items.Single().Result == "替换" && current.Result.PixelWidth == 2 &&
            !ReferenceEquals(before.Result,current.Result) && store.Find(old.Id)!.Width == 2 &&
            File.ReadAllBytes(Directory.GetFiles(LibraryRoot.Bin(manager.Root)).Single()).SequenceEqual(File.ReadAllBytes(a)) &&
            File.Exists(replacement), "全局替换未保留 ID、旧图或缓存失效");
        Console.WriteLine("PASS  项目仅换引用、全局替换保留 ID、旧版本留存、缓存与失败回滚");
        string secondProject = Path.GetFullPath("独立项目");
        var special = Import(new([a], secondProject, "", false, prefs, "images"),
            c => c.Kind == "全局同名" && !c.CanReplace ? new(ImportChoice.Rename, c.Suggested) : new(ImportChoice.Cancel));
        var projectFile = store.ListImages(secondProject).Single();
        Check(projectFile.Caption == "港口.png" && projectFile.Name != projectFile.Caption &&
            special.Items.Single().Result == "导入" && store.Find(old.Id)!.Width == 2, "项目指定全局目标时覆盖原图");
        var scan = manager.ScanAsync(null, "images/平铺", CancellationToken.None);
        wait(scan);
        Check(scan.Result.Items.Count == 2 && scan.Result.Items.All(i => i.Match != "") &&
            scan.Result.Items.Select(i => i.Hash).Distinct().Count() == 1, "扫描范围或分组错误");
        var history = new ImportHistoryWindow(store, store.History(true), true) { Opacity = 0 };
        history.Show();
        wait(history.Pending);
        Check(history.Results.Items.Count == 3 && history.Batches.SelectedIndex == 0, "扫描历史未列出整组");
        history.Batches.SelectedIndex = 1;
        history.Batches.SelectedIndex = 0;
        wait(history.Pending);
        Check(history.Results.Items.Count == 3, "历史快速切换发生串页");
        history.Results.SelectedIndex = 1;
        history.IgnoreGroups.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Button.ClickEvent));
        wait(history.Pending);
        history.Close();
        string batchId = scan.Result.Id, hash = scan.Result.Items[0].Hash;
        Check(new ResourceStore(manager.Root).Decisions(batchId)[hash] == "已忽略", "忽略状态未保存");
        List<ImportItem> Rescan()
        {
            var task = manager.ScanAsync(null, "images/平铺", CancellationToken.None);
            wait(task);
            return task.Result.Items;
        }
        Check(Rescan().All(i => i.Match == ""), "重新报告已忽略关系");
        string third = Path.Combine(folder, "第三张.png");
        File.Copy(source, third);
        string thirdId = Import(new([third], null, "images/平铺", true, prefs)).Items.Single().Resource;
        var trio = Rescan();
        Check(trio.Count == 3 && trio.All(i => i.Resource == thirdId ? i.Match != "" : i.Match == thirdId), "新增图片误报旧关系");
        store.DecideGroups(batchId, [hash], "待处理");
        Check(store.IgnoredGroups().Count == 0 && store.ReadItems(batchId).SequenceEqual(scan.Result.Items), "恢复破坏原始历史");
        store.DecideGroups(batchId, [hash], "已处理");
        Check(store.Decisions(batchId)[hash] == "已处理" && Rescan().All(i => i.Match != ""), "保留全部不应压制后续扫描");
        var all = manager.ScanAsync(null, "", CancellationToken.None);
        wait(all);
        string otherHash = store.Find(old.Id)!.Checksum;
        string original = Path.Combine(manager.Root, scan.Result.Items[0].Source);
        byte[] bytes = File.ReadAllBytes(original);
        File.WriteAllText(original, "changed");
        try { store.DecideGroups(all.Result.Id, [otherHash, hash], "已忽略"); throw new Exception("未拒绝变更文件"); }
        catch (IOException) { Check(store.Decisions(all.Result.Id).Count == 0, "多组更新未回滚"); }
        finally { File.WriteAllBytes(original, bytes); }
        store.DecideGroups(all.Result.Id, [otherHash, hash], "已忽略");
        Check(store.Decisions(all.Result.Id).Count == 2, "多组处理未保存");
        var snapshot = store.IgnoredEntries();
        Check(snapshot.Count == 2 && snapshot[0].Start >= snapshot[1].Start, "忽略记录顺序错误");
        store.DecideGroups(all.Result.Id, [snapshot[1].Hash], "已处理");
        try { store.RestoreIgnored(snapshot); throw new Exception("旧列表覆盖了新状态"); }
        catch (IOException) { Check(store.IgnoredEntries().Count == 1, "旧列表恢复未回滚"); }
        store.DecideGroups(batchId, [hash], "已忽略");
        var ignored = new ImportHistoryWindow(store) { Opacity = 0 };
        ignored.Show();
        wait(ignored.Pending);
        Check(ignored.Results.Items.Count == 2 && store.IgnoredEntries()[0].Batch == batchId, "跨批次忽略列表错误");
        ignored.Results.SelectAll();
        ignored.RestoreSelection.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Button.ClickEvent));
        wait(ignored.Pending);
        Check(ignored.Results.Items.Count == 0 && store.IgnoredGroups().Count == 0, "跨批次恢复失败");
        ignored.Close();
        store.DecideGroups(batchId, [hash], "已忽略");
        var expiry = store.IgnoredEntries().Single().Start.AddDays(180);
        int count = store.History().Count;
        Check(store.IgnoredEntries(expiry.AddTicks(-1)).Count == 1 && store.IgnoredEntries(expiry).Count == 0 &&
            store.Decisions(all.Result.Id)[snapshot[1].Hash] == "已处理" && store.History().Count == count &&
            store.ReadItems(batchId).SequenceEqual(scan.Result.Items), "到期清理边界错误或影响历史");
        Check(Rescan().All(i => i.Match != ""), "过期后未重新发现");
        Console.WriteLine("PASS  跨批次忽略列表、过期视图保护、多选恢复、180 天边界与历史隔离");
        Console.WriteLine("PASS  整组忽略、重新扫描、新成员、恢复、保留全部与外部变更保护");
        using (var legacy = new Sqlite(LibraryRoot.Index(manager.Root)))
        {
            legacy.Run("DELETE FROM ImportSummaries WHERE Batch=?", scan.Result.Id);
            legacy.Run("INSERT INTO ImportBatches VALUES('unrelated','earlier','test','完成')");
            legacy.Run("INSERT INTO ImportItems VALUES('unrelated',0,'broken')");
        }
        Check(store.History(true).Single(h => h.Id == scan.Result.Id).HasMatches &&
              store.ReadItems(scan.Result.Id).Count == 2, "旧批次查询不应加载无关明细");
        Console.WriteLine("PASS  批次明细按需读取、快速切换与无摘要旧记录");
        var conflict = new ImportConflictWindow(new("同名", replacement, store.Find(old.Id)!, old,
            "原图", "港口 (2).png", true, false, true)) { Opacity = 0 };
        conflict.Show();
        Check(conflict.Replace.IsVisible && conflict.Rename.IsVisible && !conflict.Reuse.IsVisible, "同名冲突选项错误");
        conflict.Close();
        var importDialog = new BatchImportWindow(replacePlan, ["images/平铺"]) { Opacity = 0 };
        importDialog.Show();
        Check(importDialog.Start.IsEnabled && importDialog.Storage == "images", "默认全局目标目录错误");
        importDialog.Close();
        var prefsWindow = new ConceptCanvas.Dialogs.SettingsWindow(new ConceptCanvas.Tabs.TabStrip()) { Opacity = 0, ShowInTaskbar = false };
        prefsWindow.Show();
        prefsWindow.FolderMode.SelectedIndex = 1;
        prefsWindow.UpdateLayout();
        Check(!prefsWindow.FolderAction.IsEnabled,"选择提醒未禁用静默方式");
        prefsWindow.FolderMode.SelectedIndex = 0;
        prefsWindow.UpdateLayout();
        Check(prefsWindow.FolderAction.IsEnabled,"静默方式未恢复");
        prefsWindow.Close();
        var directed = new BrowserPreferences(RouteProjectPictures:true);
        var route = new BatchImportWindow(new([],Path.GetFullPath("定向项目"),"",false,directed),[directed.PictureFolder]);
        Check(route.Storage == "images/默认资源/图片","项目图片定向失败");
        route.Close();
        var conflictDialog = new FolderConflictWindow("例子") { Opacity=0,ShowInTaskbar=false };
        conflictDialog.Show();
        conflictDialog.Close();
        Console.WriteLine("PASS  指定目录扫描、按批次分组、导入及冲突窗口");
    }

    private static void CheckLibraries(string source, ImageResource sample, Action<Task> wait)
    {
        string root = Path.GetFullPath("旧版图库"), app = Path.GetFullPath("程序");
        Check(LibraryRoot.Choose(root, app) == Path.Combine(app, "Resource"), "首次使用位置错误");
        Directory.CreateDirectory(Path.Combine(root, "images"));
        string relative = Path.Combine("images", sample.Checksum + sample.Extension);
        File.Copy(source, Path.Combine(root, relative));
        string database = Path.Combine(root, "resources.db");
        var oldId = Guid.ParseExact(sample.Checksum[..32], "N");
        var pic = new CanvasImage { ResourceId = oldId, Width = 160, Height = 120 };
        string path = Path.GetFullPath("旧图.ccanvas");
        var canvas = Guid.NewGuid();
        CanvasFile.Write(path, [pic], [], 0, 0, 1, canvasId: canvas);
        var bytes = File.ReadAllBytes(path);
        using (var db = new Sqlite(database))
        {
            db.Run("CREATE TABLE Resources(Id TEXT PRIMARY KEY, Kind TEXT, Path TEXT, Checksum TEXT UNIQUE)");
            db.Run("CREATE TABLE Images(Id TEXT PRIMARY KEY, PixelWidth INTEGER, PixelHeight INTEGER)");
            db.Run("CREATE TABLE Refs(CanvasId TEXT, ElementType TEXT, ElementId TEXT, ResourceId TEXT, PRIMARY KEY(CanvasId, ElementType, ElementId))");
            db.Run("INSERT INTO Resources VALUES(?,'Image',?,?)", oldId.ToString("N"), relative, sample.Checksum);
            db.Run("INSERT INTO Images VALUES(?,?,?)", oldId.ToString("N"), sample.Width.ToString(), sample.Height.ToString());
            db.Run("INSERT INTO Refs VALUES(?,'Image',?,?)", canvas.ToString("N"), pic.Id.ToString("N"), oldId.ToString("N"));
        }
        string empty = Directory.CreateDirectory(Path.GetFullPath("空图库")).FullName;
        LibraryRoot.ValidateSelection(empty);
        Check(!Directory.EnumerateFileSystemEntries(empty).Any(), "检查写权限留下文件");
        File.WriteAllText(Path.Combine(empty, "保留.txt"), "内容");
        try { LibraryRoot.ValidateSelection(empty); throw new Exception("非空普通目录被当成资源库"); }
        catch (IOException) { }
        LibraryRoot.ValidateSelection(root);
        var manager = new ResourceManager(root);
        var restored = (CanvasImage)CanvasFile.Read(path).Elements.Single();
        wait(manager.Cache.GetAsync(restored.ResourceId, 128));
        Check(LibraryRoot.Choose(root, app) == root && manager.Store.ListImages().Single().Id == oldId &&
            bytes.SequenceEqual(File.ReadAllBytes(path)), "旧库迁移改变原画布或丢失资源");
        using (var db = new Sqlite(database))
            Check(db.Run("SELECT ResourceId FROM Refs") == oldId.ToString("N"), "迁移丢失画布引用");
        var copy = manager.ImportAsync(source, independent: true);
        wait(copy);
        var reuse = manager.ImportAsync(source);
        wait(reuse);
        Check(copy.Result.Id != oldId && copy.Result.Id != sample.Id && copy.Result.Checksum == sample.Checksum &&
            reuse.Result.Id == oldId && manager.Store.ListImages().Count == 2, "独立副本或旧图复用失败");
        Console.WriteLine("PASS  旧库升级、v2 画布原样读取、稳定 ID、同内容独立副本与复用");

        string a = Path.GetFullPath("小说甲"), b = Path.GetFullPath("小说乙");
        var store = manager.Store;
        store.Link(a, oldId, "人物/主角", "临时");
        store.Link(a, oldId, "人物/主角", "沈岚", edit: true);
        try { store.Link(a, oldId, "人物/主角"); throw new Exception("重复添加覆盖别名"); }
        catch (IOException) { }
        store.Link(a, oldId, "参考", "旧照");
        store.Link(b, oldId, "", "参考图");
        store.Link(b, oldId, alias: null);
        store.Unlink(a, oldId, "参考");
        LibraryRoot.ValidateSelection(root);
        var reopened = new ResourceManager(root).Store;
        Check(!Directory.Exists(a) && !Directory.Exists(b) && reopened.ListImages(a).Single().Caption == "沈岚" &&
            reopened.ListImages(b).Single().Caption == "参考图" && File.Exists(Path.Combine(root, relative)),
            "项目引用未隔离或错误修改磁盘");
        try { LibraryRoot.ImageFile(root, Path.Combine("images", "..", "原图.png")); throw new Exception("接受越界路径"); }
        catch (IOException) { }
        store.CreateFolder(null, "images", "原画");
        store.CreateFolder(null, "images/原画", "立绘");
        store.CreateFolder(a, "", "设定");
        store.CreateFolder(a, "设定", "草案");
        Check(store.Folders(a).Contains("设定/草案") && !Directory.Exists(a) &&
            Directory.Exists(Path.Combine(root, "images/原画/立绘")), "实体或虚拟子库未创建");
        var original = store.Find(oldId)!;
        var originalBytes = File.ReadAllBytes(Path.Combine(root, original.RelativePath));
        store.Annotate(null, original, Annotation.Parse("人物/侠客，白塔，白塔", "全局简介"));
        store.Annotate(a, store.ListImages(a).Single(), Annotation.Parse("阵营/东煌", "甲项目"));
        var catalog = store.Catalog(a);
        Check(catalog.Matches(oldId, "人物/主角", ["人物", "白塔", "阵营/东煌"]) &&
            !catalog.Matches(oldId, "人物/主角", ["人物/侠", "白塔"]) &&
            !catalog.Matches(oldId, null, ["阵营"]) && store.Catalog(b).Get(oldId, "").Note == "" &&
            catalog.Get(oldId, null).Tags.Length == 2 &&
            File.ReadAllBytes(Path.Combine(root, original.RelativePath)).SequenceEqual(originalBytes), "项目标签泄漏或文件被改写");
        store.Pin(null, "images/原画/立绘", true);
        store.Pin(a, "设定/草案", true);
        store.Transfer(null, null, "images", "images/原画/立绘", original, false);
        store.Transfer(null, null, "images/原画/立绘", "images/原画/立绘", store.Find(oldId), false, "沈岚.png");
        store.Transfer(null, null, "images/原画", "images", null, false, "定稿");
        var moved = store.Find(oldId)!;
        string movedPath = Path.Combine(root, moved.RelativePath);
        Check(File.Exists(movedPath) && moved.Caption == "沈岚.png" && moved.RelativePath.Contains("定稿") &&
            store.ListImages(b).Single().RelativePath == moved.RelativePath && !File.Exists(Path.Combine(root, relative)),
            "移动目录后资源 ID 或项目路径异常");
        wait(new ResourceManager(root).Cache.GetAsync(((CanvasImage)CanvasFile.Read(path).Elements.Single()).ResourceId, 128));
        Check(bytes.SequenceEqual(File.ReadAllBytes(path)), "移动资源改写旧画布");
        store.Transfer(null, null, "images/定稿", "images", null, true, "副本");
        var duplicate = store.ListImages().Single(i => i.RelativePath.Contains("副本"));
        Check(duplicate.Id != oldId && duplicate.Checksum == moved.Checksum, "复制目录共享原图 ID");
        try { store.Transfer(null, a, "images/定稿/立绘", "设定", moved, false); throw new Exception("允许剪切全局原图到项目"); }
        catch (IOException) { }
        store.Transfer(null, a, "images/定稿/立绘", "设定", moved, true);
        store.Annotate(a, store.ListImages(a).Single(i => i.Folder == "设定"), Annotation.Parse("重要", "设定备注"));
        store.Transfer(a, a, "设定", "设定/草案", moved, true);
        store.Transfer(a, a, "设定/草案", "", null, false, "备选");
        store.Transfer(a, a, "备选", "", null, true, "备选副本");
        store.Transfer(a, a, "备选", "参考", moved, false);
        Check(store.ListImages(a).Any(i => i.Folder == "参考" && i.Id == oldId) &&
            store.ListImages(a).Any(i => i.Folder == "备选副本" && i.Id == oldId) &&
            store.ListImages(b).Single().Caption == "参考图" && File.Exists(movedPath), "跨库引用或复制语义错误");
        catalog = new ResourceStore(root).Catalog(a);
        Check(catalog.Get(oldId, "参考").Note == "设定备注" && catalog.Get(oldId, "备选副本").Note == "设定备注" &&
            catalog.Get(oldId, "人物/主角").Note == "甲项目" && catalog.Get(duplicate.Id, null).Note == "全局简介" &&
            catalog.Pins.Contains((true, "备选")) && catalog.Pins.Contains((false, "images/定稿/立绘")) &&
            !store.Catalog(b).Pins.Any(p => p.Project), "移动或复制未同步标签、备注及固定路径");
        store.Unlink(a, oldId, "参考");
        store.Link(a, oldId, "参考");
        Check(store.Catalog(a).Get(oldId, "参考").Note == "", "移除后残留旧项目备注");
        store.RecordUse(oldId);
        store.RecordUse(duplicate.Id);
        store.RecordUse(oldId);
        Check(store.Catalog(null).Recent.SequenceEqual(new[] {oldId, duplicate.Id}), "最近使用顺序或去重错误");
        Console.WriteLine("PASS  全局及项目属性隔离、引用迁移、固定目录和最近使用");
        try { store.Transfer(a, null, "参考", "images", moved, false); throw new Exception("允许从项目搬走原图"); }
        catch (IOException) { }
        try { store.CreateFolder(null, "images/..", "越界"); throw new Exception("允许创建越界目录"); }
        catch (IOException) { }
        try { store.Transfer(null, null, "images/定稿", "images/定稿/立绘", null, false); throw new Exception("允许递归移动"); }
        catch (IOException) { }
        using (var db = new Sqlite(database))
        {
            db.Run("CREATE TRIGGER BlockMove BEFORE UPDATE OF Path ON Resources BEGIN SELECT RAISE(ABORT,'模拟索引失败'); END");
            try { store.Transfer(null, null, "images/定稿/立绘", "images", moved, false); throw new Exception("移动应失败"); }
            catch (IOException) { }
            Check(File.Exists(movedPath) && store.Find(oldId)!.RelativePath == moved.RelativePath, "提交失败丢失原图");
            db.Run("DROP TRIGGER BlockMove");
        }
        var restoredFile = Path.Combine(root, "images", Path.GetFileName(movedPath));
        File.Move(movedPath, restoredFile);
        wait(new ResourceManager(root).Cache.GetAsync(oldId, 128));
        Check(store.Find(oldId)!.RelativePath == Path.GetRelativePath(root, restoredFile), "已移动图片未修复索引");
        var imported = manager.ImportAsync(source, directory: "images/定稿/立绘");
        wait(imported);
        Check(imported.Result.Id != oldId && File.Exists(Path.Combine(root, imported.Result.RelativePath)) &&
            Path.GetDirectoryName(imported.Result.RelativePath) == Path.Combine("images", "定稿", "立绘"), "导入目标子库错误");
        Console.WriteLine("PASS  冷读修复失效路径与指定子库导入");
        Console.WriteLine("PASS  实体及虚拟子库、复制、剪切、重命名、跨库引用、旧画布冷读与索引失败回滚");
        store.Transfer(a, a, "备选副本", "备选副本", moved, false, "甲的别名");
        store.Transfer(a, b, "备选副本", "乙副本", moved, true);
        store.Transfer(b, b, "乙副本", "乙移动", moved, false);
        Check(store.ListImages(b).Single(i => i.Folder == "乙移动").Alias == "甲的别名" &&
            store.Catalog(b).Get(oldId, "乙移动").Tags.Contains("重要") &&
            store.Catalog(a).Get(oldId, "备选副本").Note == "设定备注", "复制或同项目剪切丢失附加信息");
        store.Transfer(b, a, "乙移动", "甲移动", moved, false);
        Check(store.Catalog(a).Get(oldId, "甲移动").Note == "设定备注" &&
            store.Catalog(b).Get(oldId, "乙移动").Note == "", "跨项目移动残留源备注");
        store.Transfer(a, b, "备选副本", "", null, false);
        Check(!store.Folders(a).Contains("备选副本") && store.Catalog(b).Get(oldId, "备选副本").Note == "设定备注" &&
            store.ListImages(b).Single(i => i.Folder == "备选副本").Alias == "甲的别名", "虚拟目录转移失败");
        store.CreateFolder(null, "images", "副本测试");
        var copied = manager.CopyOriginalsAsync(b, [("备选副本", oldId)], "images/副本测试",
            _ => throw new Exception("不应冲突"));
        wait(copied);
        Check(copied.Result.Items.Single().Result == "导入" &&
            store.ListImages().Any(i => i.Id != oldId && i.RelativePath.Contains("副本测试") &&
                i.Caption == store.Find(oldId)!.Caption && i.Checksum == moved.Checksum), "项目复制到全局未使用当前原图");
        Console.WriteLine("PASS  同项目及跨项目附加信息、虚拟目录与全局副本");
        string broken = Path.GetFullPath("升级回滚");
        Directory.CreateDirectory(broken);
        using (var db = new Sqlite(Path.Combine(broken, "resources.db")))
        {
            db.Run("CREATE TABLE Resources(Id TEXT PRIMARY KEY, Kind TEXT, Path TEXT, Checksum TEXT UNIQUE)");
            db.Run("INSERT INTO Resources VALUES('old','Image','a','hash')");
            db.Run("CREATE TABLE Projects(Id TEXT)");
            try { new ResourceStore(broken).ListImages(); throw new Exception("索引冲突未被拦截"); }
            catch (IOException) { }
            Check(db.Run("PRAGMA user_version") == "0" && db.Run("SELECT Id FROM Resources") == "old",
                "升级失败后原表没有回滚");
        }
        Console.WriteLine("PASS  项目虚拟路径、别名隔离、移除引用、路径边界与迁移失败回滚");
    }

    internal static void Run(MainWindow window, MainWindowViewModel vm, Action<Task> wait)
    {
        var manager = ResourceManager.Shared;
        string file = Path.GetFullPath("原图.png");
        string second = Path.GetFullPath("同一张图.png");
        using (var input = Application.GetResourceStream(new Uri("Resources/Icons/Logo.png", UriKind.Relative)).Stream)
        using (var output = File.Create(file)) input.CopyTo(output);
        File.Copy(file, second);
        var imports = Task.WhenAll(manager.ImportAsync(file), manager.ImportAsync(second));
        wait(imports);
        var asset = imports.Result[0];
        var stored = Path.Combine(manager.Root, asset.RelativePath);
        Check(imports.Result[1] == asset && File.Exists(file) && File.Exists(stored) &&
            Directory.GetFiles(Path.GetDirectoryName(stored)!).Length == 1, "原图丢失或重复入库");
        CheckLibraries(file, asset, wait);
        CheckGeneralImports(Path.GetFullPath("通用文件导入验收"),wait);
        CheckImports(file, wait);
        CheckMerge(file, wait);
        CheckTrash(file, wait);
        CheckRepair(file, wait);
        CheckUncheck(file, wait);
        CheckBrowserRevision(file,wait);
        CheckJobs(file, wait);
        CheckNotices(window, file, wait);
        CheckExpiry(file, wait);
        var another = asset with { Alias = "下一张" };
        var previewWindow = new ImagePreviewWindow([asset, another], asset) { Opacity = 0 };
        previewWindow.Show();
        wait(previewWindow.ShowImageAsync(1));
        Check(previewWindow.Picture.Source != null && previewWindow.Title.Contains("下一张") &&
            previewWindow.Previous.IsEnabled && !previewWindow.Next.IsEnabled && window.IsEnabled, "预览切换错误");
        var activeView = new ImageElementView(new CanvasImage { ResourceId = asset.Id, Width = 128, Height = 128 });
        var imageHost = new Window { Content = new System.Windows.Controls.Grid { Children = { activeView } }, Opacity = 0 };
        imageHost.Show();
        wait(activeView.ShowAsync(1));
        Check(activeView.Displayed != null, "删除前画布未显示图片");
        wait(manager.TrashAsync(manager.Store.PlanTrash([asset])));
        for (int i = 0; i < 100 && (activeView.Displayed != null || previewWindow.Picture.Source != null); i++) wait(Task.Delay(10));
        Check(activeView.Displayed == null && previewWindow.Picture.Source == null, "移入回收站后仍显示过时缓存");
        wait(manager.RestoreAsync(manager.Store.BinItems().Single(i => i.Deleted), false));
        for (int i = 0; i < 100 && (activeView.Displayed == null || previewWindow.Picture.Source == null); i++) wait(Task.Delay(10));
        Check(activeView.Displayed != null && previewWindow.Picture.Source != null, "恢复后未自动刷新画布和预览");
        imageHost.Close();
        Console.WriteLine("PASS  已打开画布和预览窗口删除后清空、恢复后自动刷新");
        previewWindow.Close();
        Console.WriteLine("PASS  独立图片预览、相邻切换与边界");
        var isolated = new MainWindowViewModel();
        var browser = new ResourcePageView();
        var host = new Window { Content = browser, DataContext = isolated, Opacity = 0, ShowInTaskbar = false };
        host.Show();
        wait(browser.ReloadAsync());
        void SnapshotBrowser(string name)
        {
            if (Environment.GetEnvironmentVariable("CC_BROWSER_PREVIEW") is not string output) return;
            host.UpdateLayout();
            browser.Dispatcher.Invoke(() => { }, System.Windows.Threading.DispatcherPriority.ApplicationIdle);
            host.UpdateLayout();
            var bmp = new RenderTargetBitmap((int)browser.ActualWidth, (int)browser.ActualHeight, 96, 96,
                System.Windows.Media.PixelFormats.Pbgra32);
            bmp.Render(browser);
            var enc = new PngBitmapEncoder();
            enc.Frames.Add(BitmapFrame.Create(bmp));
            using var fs = File.Create(Path.Combine(output,name+".png"));
            enc.Save(fs);
        }
        host.Width = 1100;
        host.Height = 660;
        SnapshotBrowser("home");
        var linkWindow = new ProjectReferenceWindow(Path.GetFullPath("弹窗测试"),asset,false,["人物","人物/主角"])
            { Opacity=0, ShowInTaskbar=false };
        linkWindow.Show();
        Check(linkWindow.Destination.Items.Count == 3,"项目目录选择不完整");
        linkWindow.Close();
        browser.Navigate("全局资源库/默认资源/图片");
        browser.HorizontalAlignment = HorizontalAlignment.Left;
        browser.Width = 328;
        host.UpdateLayout();
        SnapshotBrowser("crumbs");
        Check(browser.Crumbs.Children.OfType<System.Windows.Controls.Button>().Any(b => b.Content as string == "…"),
            "窄栏未折叠多级目录");
        browser.Width = double.NaN;
        browser.HorizontalAlignment = HorizontalAlignment.Stretch;
        browser.Navigate(ResourcePageView.Home);
        host.UpdateLayout();
        browser.Navigate(ResourcePageView.Bin);
        wait(((ArchivePane)browser.ArchiveHost.Content).Pending);
        browser.Navigate(ResourcePageView.Versions);
        wait(((ArchivePane)browser.ArchiveHost.Content).Pending);
        Click(browser.Back);
        Check(browser.Location == ResourcePageView.Bin, "回收站导航异常");
        browser.Navigate(ResourcePageView.Global);
        browser.AskName(ResourcePageView.Global,null,".md");
        SnapshotBrowser("edit");
        Check(browser.NewName.TextAlignment == TextAlignment.Center && browser.Cards.FocusVisualStyle == null,
            "命名文本未居中或容器仍有焦点虚线");
        wait(browser.CommitNameAsync("世界观设定"));
        wait(browser.ReplayAsync(false));
        Check(browser.Entries.All(e => e.Label != "世界观设定.md"),"撤销创建失败 · "+browser.Status.Text);
        var occupied = Path.Combine(manager.Root,"images","世界观设定.md");
        File.WriteAllText(occupied,"保留现有文件");
        try
        {
            wait(browser.ReplayAsync(true));
            Check(File.ReadAllText(occupied) == "保留现有文件" && browser.Entries.All(e=>e.Label!="世界观设定.md"),
                "重做错误覆盖同名文件");
        }
        finally { File.Delete(occupied); }
        wait(browser.ReplayAsync(true));
        var world = browser.Entries.Single(e => e.Label == "世界观设定.md");
        browser.SelectEntry(browser.Entries.IndexOf(world),0);
        Check(browser.HandleFileKey(System.Windows.Input.Key.F2,modifiers:0),"F2 失效");
        wait(browser.CommitNameAsync("改名.md"));
        wait(browser.ReplayAsync(false));
        Check(browser.Entries.Any(e=>e.Label=="世界观设定.md"),"文档改名撤销失败 · "+browser.Status.Text);
        wait(browser.ReplayAsync(true));
        Check(browser.Entries.Any(e=>e.Label=="改名.md"),"文档改名重做失败");
        wait(browser.ReplayAsync(false));
        browser.SelectEntry(browser.Entries.FindIndex(e => e.Label=="世界观设定.md"),0);
        Check(browser.HandleFileKey(System.Windows.Input.Key.C,modifiers:System.Windows.Input.ModifierKeys.Control),"复制快捷键失效");
        wait(browser.PasteAsync(browser.Location));
        Check(browser.Entries.Count(e=>e.Text!=null)==2,"文档粘贴失败");
        wait(browser.ReplayAsync(false));
        Check(browser.Entries.Count(e=>e.Text!=null)==1,"复制撤销失败");
        browser.SelectEntry(browser.Entries.FindIndex(e => e.Label=="世界观设定.md"),0);
        Check(browser.HandleFileKey(System.Windows.Input.Key.X,modifiers:System.Windows.Input.ModifierKeys.Control) &&
            browser.Status.Parent == browser.PageStatus,"剪切快捷键或状态栏挂载失效");
        wait(browser.PasteAsync("全局资源库/默认资源/文档"));
        Check(manager.Store.ListDocuments(null).Single().Directory=="images/默认资源/文档","剪切未移动文档");
        wait(browser.ReplayAsync(false));
        Check(browser.Entries.Any(e=>e.Label=="世界观设定.md"),"移动撤销失败");
        var imageEntry = browser.Entries.Single(e=>e.Image != null);
        wait(browser.TransferAsync([imageEntry],browser.Location,false,"测试改名.png"));
        Check(browser.Entries.Any(e=>e.Label=="测试改名.png"),"图片重命名失败");
        wait(browser.ReplayAsync(false));
        Check(browser.Entries.Any(e=>e.Image==asset) && File.Exists(stored),"图片改名撤销未恢复原路径");
        browser.AskName(browser.Location,null,".txt");
        var escape = new System.Windows.Input.KeyEventArgs(System.Windows.Input.Keyboard.PrimaryDevice,
            PresentationSource.FromVisual(browser),Environment.TickCount,System.Windows.Input.Key.Escape)
            { RoutedEvent=System.Windows.Input.Keyboard.PreviewKeyDownEvent };
        browser.NewName.RaiseEvent(escape);
        Check(escape.Handled && !browser.NewName.IsVisible,"Esc 未退出命名");
        browser.AskName(browser.Location,null);
        browser.NewName.Text = "跳转前提交";
        browser.Navigate("全局资源库/默认资源");
        for (int n=0; n<200 && browser.Location==ResourcePageView.Global; n++) wait(Task.Delay(10));
        Check(browser.Location=="全局资源库/默认资源" && manager.Store.Folders(null).Contains("images/跳转前提交"),
            "切换目录前未提交");
        wait(browser.ReplayAsync(false));
        browser.Navigate(ResourcePageView.Global);
        Check(browser.MoveSelection(System.Windows.Input.Key.Home,0) && browser.MoveSelection(System.Windows.Input.Key.Right,System.Windows.Input.ModifierKeys.Shift)
            && browser.Snapshot().Selected.Length == 2, "键盘扩选失败");
        browser.Search.Text = "世界观";
        host.UpdateLayout();
        SnapshotBrowser("search");
        Check(browser.ClearSearch.IsVisible, "搜索清除按钮未显示");
        Check(browser.Entries.Single().Label == "世界观设定.md","中文文档检索失败");
        // Concurrent content deduplication may keep either Chinese filename.
        browser.Search.Text = Path.GetFileNameWithoutExtension(asset.Caption);
        Check(browser.Entries.Any(i => i.Image?.Id == asset.Id),"中文图片检索失败");
        browser.Search.Clear();
        Check(browser.Snapshot().Selected.Length == 2 && !browser.Snapshot().List,"关闭搜索丢失原选择或视图");
        browser.Navigate(ResourcePageView.Home);
        Check(browser.Overview.IsVisible && browser.Places.Children.Count >= 3 && browser.Feeds.Children.Count == 3 &&
            !browser.NewTool.IsEnabled && browser.MoreActions.IsVisible, "主页分区或固定工具异常");
        Check(BrowserPreferences.TypeOf(".PNG") == "图片" && BrowserPreferences.TypeOf(".unknown") == "其他" &&
            new BrowserPreferences().RecentLimit == 6, "资源类型或访问数量默认值异常");
        Click((System.Windows.Controls.Button)browser.Feeds.Children[1]);
        Check(browser.Entries.Any(i => i.Image?.Id == asset.Id), "最近导入未显示已入库图片");
        Click((System.Windows.Controls.Button)browser.Feeds.Children[0]);
        browser.Navigate(ResourcePageView.Pending);
        Check(!browser.NewTool.IsEnabled && browser.Entries.All(i => i.Image != null), "待整理暴露普通目录操作");
        browser.Navigate(ResourcePageView.Home);
        Check(browser.Location == ResourcePageView.Home, "首次打开应进入资源主页");
        browser.Navigate(ResourcePageView.Global);
        Check(browser.Entries.Any(i => i.Label == "默认资源") && !browser.Entries.Any(i => i.Label is "images" or "Uncheck"),
            "全局库不得暴露内部目录");
        browser.Navigate(ResourcePageView.All);
        browser.Navigate(ResourcePageView.Global);
        host.UpdateLayout();
        CheckBrowserLayout(browser,host);
        var selectedNode = (System.Windows.Controls.TreeViewItem)browser.Tree.SelectedItem;
        selectedNode.IsExpanded = false;
        browser.Navigate("全局资源库/默认资源/图片");
        Check(!selectedNode.IsExpanded && browser.NewTool.IsEnabled, "路径变化展开了导航树或未更新工具");
        browser.Navigate(ResourcePageView.All);
        browser.Navigate(ResourcePageView.Global);
        selectedNode.Focus();
        host.UpdateLayout();
        var selectedRow = selectedNode.Template.FindName("Row", selectedNode) as System.Windows.Controls.Border;
        Check(selectedRow != null && selectedRow.Background == selectedNode.FindResource("Brush.ButtonPressedBackground"),
            "导航树选中行没有使用主题背景");
        browser.Back.Focus();
        var testBrush = System.Windows.Media.Brushes.Coral;
        browser.Tree.Resources["Brush.ButtonPressedBackground"] = testBrush;
        host.UpdateLayout();
        Check(selectedNode.IsSelected && !selectedNode.IsKeyboardFocused && selectedRow!.Background == testBrush,
            "导航树失焦或主题变化后丢失选中样式");
        browser.Tree.Resources.Remove("Brush.ButtonPressedBackground");
        Console.WriteLine("PASS  资源导航树选中、失焦和动态主题更新");
        host.Width = 1080;
        host.Height = 540;
        browser.HorizontalAlignment = HorizontalAlignment.Left;
        foreach (int width in new[] { 126, 196, 250, 328, 560, 980 })
        {
            browser.Width = width;
            host.UpdateLayout();
            if (width == 328) SnapshotBrowser("small");
            Check(browser.MoreActions.IsVisible && browser.MoreActions.TranslatePoint(
                new System.Windows.Point(browser.MoreActions.ActualWidth,0),browser).X <= width,
                $"宽度 {width} 的更多菜单不可用");
            Check(browser.Search.ActualWidth >= 95 &&
                browser.Import.TranslatePoint(new System.Windows.Point(browser.Import.ActualWidth, 0), browser).X <= width &&
                (browser.MoreActions.IsVisible || browser.ViewAction.IsVisible), $"宽度 {width} 的搜索或工具不可用");
        }
        browser.Width = double.NaN;
        browser.HorizontalAlignment = HorizontalAlignment.Stretch;
        host.UpdateLayout();
        Console.WriteLine("PASS  六档宽度下的资源搜索、导入与紧凑工具栏");
        void Click(System.Windows.Controls.Button button) =>
            button.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Button.ClickEvent));
        Click(browser.Back);
        Check(browser.Location == ResourcePageView.All, "后退失败");
        Click(browser.Forward);
        Check(browser.Entries.Single(i => i.Image != null).Image?.Id == asset.Id, "前进没有恢复图片目录");
        browser.SelectEntry(browser.Entries.FindIndex(i => i.Image != null), System.Windows.Input.ModifierKeys.None);
        Check(browser.Snapshot().Selected.Length == 1 && browser.TargetCanvas == null &&
            isolated.TabManager.Count == 0, "无画布时选择图片错误");
        wait(isolated.OpenPageAsync(PageDefinition.Canvas, "临时画布"));
        Check(browser.TargetCanvas != null, "打开画布后目标不可用");
        wait(isolated.Navigation.CloseTabAsync(isolated.TabManager.SelectedItem!));
        Check(browser.TargetCanvas == null && browser.Entries.Count(i => i.Image != null) == 1, "关闭最后画布影响浏览");
        var projectA = Path.GetFullPath("项目甲");
        manager.Store.Link(projectA, asset.Id, "人物/主角", "沈岚");
        manager.Store.Annotate(null, asset, Annotation.Parse("人物/侠客,白塔", "原图简介"));
        manager.Store.Annotate(projectA, manager.Store.ListImages(projectA).Single(), Annotation.Parse("主角", "甲的备注"));
        manager.Store.Pin(projectA, "人物/主角", true);
        isolated.SetProject(projectA);
        wait(browser.ReloadAsync());
        browser.Navigate("项目资源库/人物");
        browser.Search.Text = "沈岚";
        browser.SetRecursive(false);
        Check(browser.Entries.Count == 0,"仅当前目录仍匹配下级文件");
        browser.SetRecursive(true);
        browser.RevealResult(browser.Entries.Single());
        Check(browser.Location == "项目资源库/人物/主角" && browser.Snapshot().Selected.Length == 1,"搜索定位失败");
        browser.Navigate("项目资源库/人物");
        browser.Search.Text = "沈岚";
        Check(browser.Entries.Single().Image?.Caption == "沈岚", "搜索未覆盖项目子目录和别名");
        browser.SelectEntry(0, System.Windows.Input.ModifierKeys.None);
        browser.ShowPane("详情");
        Check(browser.NotesInput.Text == "甲的备注" && browser.Inherited.Text.Contains("原图简介"), "详情未分隔两层属性");
        browser.NotesInput.Text = "项目草稿";
        browser.TagsInput.Text = "待整理";
        var beforeDraft = browser.Snapshot();
        browser.Navigate(ResourcePageView.All);
        browser.SelectEntry(0, System.Windows.Input.ModifierKeys.None);
        Check(browser.NotesInput.Text == "原图简介", "项目草稿污染全局属性");
        wait(browser.RestoreAsync(beforeDraft));
        Check(browser.NotesInput.Text == "项目草稿" && browser.TagsInput.Text == "待整理" &&
            browser.SaveDetails.Content.ToString()!.Contains('*'), "切换目录后草稿丢失");
        browser.NotesInput.Text = "甲的备注";
        browser.TagsInput.Text = "主角";
        Check(!browser.SaveDetails.Content.ToString()!.Contains('*'), "改回原值未清除草稿");
        Console.WriteLine("PASS  资源属性草稿保留、撤销和项目隔离");
        browser.ShowPane("标签");
        browser.TagQuery.Text = "侠客";
        Check(browser.TagTree.Items.Count == 1, "扁平搜索标签失败");
        browser.SetFilter("人物", true);
        browser.SetFilter("主角", true);
        Check(browser.Entries.Count == 1, "多标签和名称组合未命中");
        browser.SelectEntry(0, System.Windows.Input.ModifierKeys.None);
        var position = browser.Snapshot();
        browser.Navigate(ResourcePageView.Global);
        wait(browser.RestoreAsync(position));
        Check(browser.Location == "项目资源库/人物" && browser.Search.Text == "沈岚" &&
            browser.Snapshot().Selected.Length == 1, "迁移后丢失位置、搜索或选择");
        Check(browser.Snapshot().Tags.Length == 2, "迁移时丢失标签条件");
        browser.Navigate(ResourcePageView.Project);
        Check(browser.Entries.Single().Image?.Id == asset.Id, "清除路径后标签条件失效");
        browser.SetFilter("人物", false);
        browser.SetFilter("主角", false);
        browser.ShowPane("");
        browser.Navigate(ResourcePageView.Quick);
        Check(browser.Entries.Single().Path == "项目资源库/人物/主角", "项目快捷入口缺失");
        browser.Navigate("项目资源库/人物");
        Console.WriteLine("PASS  详情窗格、标签搜索、交集、清除路径与快捷访问");
        using (var db = new Sqlite(LibraryRoot.Index(manager.Root)))
        {
            db.Run("BEGIN IMMEDIATE");
            for (int i = 0; i < 120; i++)
                db.Run("INSERT INTO ProjectImages SELECT Id,?,?,? FROM Projects WHERE Root=?",
                    asset.Id.ToString("N"), "人物/分组" + i, "角色" + i, projectA.ToUpperInvariant());
            db.Run("COMMIT");
        }
        host.Width = 440;
        host.Height = 420;
        wait(browser.ReloadAsync());
        browser.Search.Text = "角色";
        host.UpdateLayout();
        Check(browser.Entries.Count == 120 && browser.Cards.Children.Count is > 0 and < 50, $"连续滚动未按需创建控件 {browser.Entries.Count} 项 / {browser.Cards.Children.Count} 个控件");
        browser.SelectEntry(0, System.Windows.Input.ModifierKeys.None);
        browser.SelectEntry(2, System.Windows.Input.ModifierKeys.Shift);
        browser.SelectEntry(8, System.Windows.Input.ModifierKeys.Control);
        Check(browser.Snapshot().Selected.Length == 4, "连续或跳选异常");
        browser.Scroll.ScrollToEnd();
        host.UpdateLayout();
        Check(browser.Scroll.VerticalOffset > 0 && browser.Cards.Children.Count is > 0 and < 50, "滚动后未回收缩略图");
        Console.WriteLine("PASS  资源主页、导航历史、搜索、连续滚动与多选");
        isolated.SetProject(Path.GetFullPath("项目乙"));
        wait(browser.ReloadAsync());
        Check(browser.Location == ResourcePageView.Project && browser.Entries.Count == 0, "切换项目后仍显示上一个项目的图片");
        browser.Navigate(ResourcePageView.All);
        Check(browser.Entries.Single(e => e.Text != null).Label == "世界观设定.md", "切换项目后全局文档丢失");
        var item = browser.Entries.Single(e => e.Image != null);
        browser.CaptureEntries([item], false);
        browser.Navigate(ResourcePageView.Project);
        wait(browser.PasteAsync(browser.Location));
        Check(browser.Entries.Single().Image?.Id == asset.Id && File.Exists(stored), "粘贴到项目没有保留全局原图");
        manager.Store.CreateFolder(isolated.ProjectRoot!, "", "剪切测试");
        browser.CaptureEntries([browser.Entries.Single()], true);
        wait(browser.PasteAsync("项目资源库/剪切测试"));
        browser.Navigate("项目资源库/剪切测试");
        Check(browser.Entries.Single().Image?.Id == asset.Id && manager.Store.ListImages(isolated.ProjectRoot).Count == 1,
            "剪切引用时产生了额外副本");
        var savedPreferences = BrowserPreferences.Current;
        Check(new BrowserPreferences().WarnCrossLibraryCut, "跨层剪切默认未提醒");
        BrowserPreferences.Save(savedPreferences with { WarnCrossLibraryCut = false });
        var projectEntry = browser.Entries.Single();
        browser.CaptureEntries([item], true);
        wait(browser.PasteAsync(ResourcePageView.Project));
        Check(manager.Store.ListImages(isolated.ProjectRoot).Count == 1, "关闭弹窗后允许全局剪切到项目");
        browser.CaptureEntries([projectEntry], true);
        wait(browser.PasteAsync(ResourcePageView.Global));
        Check(manager.Store.ListImages().Count == 1 && manager.Store.ListImages(isolated.ProjectRoot).Count == 1,
            "关闭弹窗后允许项目剪切到全局");
        BrowserPreferences.Save(savedPreferences);
        string previous = isolated.ProjectRoot!;
        isolated.SetProject(Path.GetFullPath("项目丙"));
        wait(browser.ReloadAsync());
        wait(browser.PasteAsync(ResourcePageView.Project));
        Check(manager.Store.ListImages(previous).Count == 0 && manager.Store.ListImages(isolated.ProjectRoot).Single().Id == asset.Id,
            "被拦截的剪切未保留或跨项目粘贴错误");
        browser.Navigate(ResourcePageView.Project);
        wait(browser.TransferAsync([browser.Entries.Single()], ResourcePageView.Global, false));
        Check(browser.Location == ResourcePageView.Global && browser.Snapshot().Selected.Length == 1 &&
            File.Exists(stored), "项目拖回全局应只定位原图");
        var targetProject = isolated.ProjectRoot!;
        manager.Store.Transfer(targetProject, targetProject, "", "另一处", asset, true);
        browser.CaptureEntries([new("甲", ResourcePageView.Project, asset), new("乙", ResourcePageView.Project + "/另一处", asset)], true);
        wait(browser.PasteAsync(ResourcePageView.Project + "/合并目标"));
        wait(browser.PasteAsync(ResourcePageView.Project + "/重试目标"));
        var pathsAfterRetry = manager.Store.ListImages(targetProject).Select(i => i.Folder).ToHashSet();
        Check(pathsAfterRetry.SetEquals(["合并目标", "重试目标"]), "部分完成后重试仍然处理已移动项");
        Console.WriteLine("PASS  跨项目剪切、双向拦截与多选冲突后重试");
        Console.WriteLine("PASS  跨库粘贴、剪切项目引用与定位原图");
        browser.Navigate(ResourcePageView.Home);
        host.Close();
        Console.WriteLine("PASS  项目库浏览、位置恢复与项目切换");
        Console.WriteLine("PASS  无画布浏览图片、打开及关闭最后一张画布");
        string Scalar(string sql)
        {
            using var db = new Sqlite(LibraryRoot.Index(manager.Root));
            return db.Run(sql) ?? "";
        }
        Check(Scalar("SELECT count(*) FROM Resources") == "1" &&
            Scalar("SELECT PixelWidth FROM Images") == asset.Width.ToString(), "图片登记失败");
        var bitmaps = Task.WhenAll(Enumerable.Range(0, 8).Select(_ => manager.Cache.GetAsync(asset.Id, 300)));
        wait(bitmaps);
        Check(bitmaps.Result.All(b => b.IsFrozen && ReferenceEquals(b, bitmaps.Result[0])) &&
            bitmaps.Result[0].PixelWidth <= 512, "并发解码未共享同一冻结图片");
        int decoded = 0;
        var tiny = new ImageCache((_, _) => { decoded++; return bitmaps.Result[0]; }, 1);
        wait(tiny.GetAsync(asset.Id, 300));
        wait(tiny.GetAsync(asset.Id, 300));
        Check(decoded == 2, "缓存预算未淘汰旧图片");

        string path = Path.GetFullPath("素材测试.ccanvas");
        string copy = Path.GetFullPath("素材副本.ccanvas");
        string bad = Path.GetFullPath("损坏.png");
        File.WriteAllText(bad, "not a png");
        wait(vm.OpenPageAsync(PageDefinition.Canvas, "素材检查"));
        var canvas = (CanvasPageView)vm.CurrentPage!;
        var page = (CanvasPageController)canvas.DataContext;
        var center = new System.Windows.Point(canvas.Viewport.ActualWidth / 2, canvas.Viewport.ActualHeight / 2);
        wait(canvas.ImportImagesAsync([bad], center));
        Check(canvas.ImageNotice.IsVisible && page.Elements.Count == 0, "损坏图片不应创建元素");
        Check(canvas.InsertImages([asset, asset]) && page.UndoCount == 1 && page.Elements.Count == 2 &&
            canvas.NavigateHistory(false) && page.Elements.Count == 0, "资源多选插入未合并");
        wait(canvas.ImportImagesAsync([file, bad, second], center));
        var batch = page.Elements.ToArray();
        Check(batch.Length == 2 && canvas.ImageNotice.IsVisible && page.UndoCount == 1 &&
            canvas.NavigateHistory(false) && page.Elements.Count == 0 && File.Exists(stored), "部分导入撤销错误");
        wait(canvas.ImportImagesAsync([bad], center));
        Check(page.RedoCount == 1 && canvas.NavigateHistory(true) && page.Elements.SequenceEqual(batch) &&
            canvas.NavigateHistory(false), "失败导入清空重做或重做改变顺序");
        Console.WriteLine("PASS  图片批量插入、部分成功、整批撤销重做与原图保留");
        wait(canvas.ImportImagesAsync([file, second], center));
        var images = canvas.World.Children.OfType<ImageElementView>().ToArray();
        Check(images.Length == 2 && images[0].Model.Id != images[1].Model.Id &&
            images.All(i => i.Model.ResourceId == asset.Id) && page.SaveStatus == "未保存", "导入图片元素重复或丢失");
        wait(Task.WhenAll(images.Select(i => i.ShowAsync(1))));
        Check(images[0].Displayed != null && ReferenceEquals(images[0].Displayed, images[1].Displayed), "元素未显示共享图片");
        images[0].ResizeImage(-480);
        images[0].Model.X = -240;
        images[0].Model.Y = -100;
        images[0].Place();
        images[1].ResizeImage(-720);
        images[1].Model.X = 50;
        images[1].Model.Y = -75;
        images[1].Place();
        window.UpdateLayout();
        if (Environment.GetEnvironmentVariable("CC_IMAGE") is string screenshot)
        {
            var visual = (FrameworkElement)window.Content;
            var bmp = new RenderTargetBitmap((int)visual.ActualWidth, (int)visual.ActualHeight, 96, 96,
                System.Windows.Media.PixelFormats.Pbgra32);
            bmp.Render(visual);
            var png = new PngBitmapEncoder();
            png.Frames.Add(BitmapFrame.Create(bmp));
            using var stream = File.Create(screenshot);
            png.Save(stream);
        }
        var a = images[0].Model;
        var b = images[1].Model;
        page.Connect(a, b, "同名"); page.Connect(a, b, "同名"); page.Connect(b, a, "同名");
        page.SaveTo(path);
        var saved = CanvasFile.Read(path);
        Check(saved.Edges.Count == 3 && saved.Edges.Count(e => e.From.Id == a.Id) == 2 &&
            saved.Edges.All(e => e.Label == "同名"), "重复关系被合并");
        Check(page.IndexWarning == null && Scalar("SELECT count(*) FROM Refs") == "2", "引用登记失败");
        File.Copy(path, copy);
        wait(vm.OpenLocalFileAsync(copy));
        var other = (CanvasPageController)((CanvasPageView)vm.CurrentPage!).DataContext;
        Check(other.CanvasId != page.CanvasId && CanvasFile.Read(copy).CanvasId == page.CanvasId, "外部副本未分离或提前写盘");
        other.SaveTo(copy);
        Check(Scalar("SELECT count(*) FROM Refs") == "4", "跨画布引用覆盖");
        wait(vm.Navigation.CloseTabAsync(vm.TabManager.SelectedItem!));
        wait(vm.OpenLocalFileAsync(path));
        Check(canvas.TryDeleteSelection() && page.Elements.Count == 1, "图片删除失败");
        Check(Scalar("SELECT count(*) FROM Refs") == "4", "未保存操作改写引用表");
        page.SaveTo(path);
        Check(Scalar("SELECT count(*) FROM Refs") == "3" && File.Exists(stored), "删除引用误删资源");
        wait(vm.Navigation.CloseTabAsync(vm.TabManager.SelectedItem!));
        File.Delete(file);
        File.Delete(second);
        wait(vm.OpenLocalFileAsync(path));
        var reopened = ((CanvasPageView)vm.CurrentPage!).World.Children.OfType<ImageElementView>().Single();
        wait(reopened.ShowAsync(1));
        Check(reopened.Displayed != null && reopened.Model.Width == a.Width, "重开图片失败");
        wait(vm.Navigation.CloseTabAsync(vm.TabManager.SelectedItem!));
        string hidden = stored + ".missing";
        File.Move(stored, hidden);
        var cold = new ResourceManager(manager.Root);
        try { wait(cold.Cache.GetAsync(asset.Id, 120)); throw new Exception("未检测图片缺失"); }
        catch (FileNotFoundException) { }
        File.Move(hidden, stored);
        wait(cold.Cache.GetAsync(asset.Id, 120));
        File.Delete(LibraryRoot.Index(manager.Root));
        wait(new ResourceManager(manager.Root).Cache.GetAsync(asset.Id, 120));
        Check(Scalar("SELECT count(*) FROM Images") == "1", "索引丢失后未恢复图片记录");
        wait(vm.OpenPageAsync(PageDefinition.Canvas, "素材插入测试"));
        var destination = vm.TabManager.SelectedItem!;
        var view = (CanvasPageView)vm.CurrentPage!;
        var model = (CanvasPageController)view.DataContext;
        int originalCount = vm.TabManager.Count;
        void Move(MainWindow.HostPosition target) => wait(window.MoveResourceAsync(target));
        void OpenTool() => Move(MainWindow.HostPosition.Window);
        window.ProjectButton.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Button.ClickEvent));
        wait(Task.CompletedTask);
        Check(window.EmptyProject.IsVisible && !window.ProjectTree.IsVisible, "未选项目时没有文件夹入口");
        var leftPoint = window.WorkspaceBody.PointToScreen(new System.Windows.Point(12, 100));
        var rightPoint = window.WorkspaceBody.PointToScreen(new System.Windows.Point(window.WorkspaceBody.ActualWidth - 8, 100));
        Check(window.ShowDockHint(leftPoint) && window.SideHint.HorizontalAlignment == HorizontalAlignment.Left &&
            window.ShowDockHint(rightPoint) && window.SideHint.HorizontalAlignment == HorizontalAlignment.Right,
            "左右停靠区域识别错误");
        window.ShowDockHint(null);
        Move(MainWindow.HostPosition.Left);
        Check(window.LeftLibrary.IsVisible && window.ResourceTool == null && vm.CurrentPage == view, "左侧资源未打开");
        Move(MainWindow.HostPosition.Right);
        Check(!window.LeftRail.IsVisible && window.RightHost.IsVisible && !view.DetailsVisible, "资源未迁移至右侧");
        OpenTool();
        wait(Task.CompletedTask);
        var tool = window.ResourceTool!;
        OpenTool();
        window.Activate();
        wait(Task.CompletedTask);
        Check(window.IsEnabled && window.ResourceTool == tool && tool.Owner == window && tool.IsVisible &&
            vm.CurrentPage == view && vm.TabManager.Count == originalCount, "浮窗阻塞主窗口、重复创建或占用了标签");
        double initialLeft = tool.Left;
        tool.Left = window.Left - 32;
        wait(Task.CompletedTask);
        Check(tool.Left < window.Left && tool.IsVisible, "资源窗口不能独立移动到主窗口边界外");
        tool.Left = initialLeft;
        var library = tool.Browser;
        wait(library.ReloadAsync());
        Check(library.TargetCanvas == destination, "资源页未选中最近画布");
        library.Navigate(ResourcePageView.All);
        tool.UpdateLayout();
        Check(library.Entries.Count == 1, "浮窗图片数量错误");
        wait(vm.OpenPageAsync(PageDefinition.Canvas, "切换目标测试"));
        var temporary = vm.TabManager.SelectedItem!;
        Check(library.TargetCanvas == temporary, "浮窗未跟随新画布");
        wait(vm.Navigation.CloseTabAsync(temporary));
        Check(library.TargetCanvas == destination, "浮窗保留了已关闭的画布");
        Check(window.RightHost.Content == null && window.LeftHost.Content == null && view.DetailsVisible,
            "浮窗迁移后仍有停靠副本");
        tool.UpdateLayout();
        if (Environment.GetEnvironmentVariable("CC_LIBRARY") is string preview)
        {
            if (Environment.GetEnvironmentVariable("CC_WIDE") != null)
            {
                manager.Store.Annotate(null, library.Entries.Single().Image!, Annotation.Parse("场景/白塔，参考", "港口入口"));
                wait(library.ReloadAsync());
                tool.Width = 980;
                tool.Height = 720;
                library.SelectEntry(0, System.Windows.Input.ModifierKeys.None);
                library.ShowPane("详情");
                wait(ResourceManager.Shared.Cache.GetAsync(asset.Id, 512));
                tool.UpdateLayout();
            }
            var visual = (FrameworkElement)tool.Content;
            var bmp = new RenderTargetBitmap((int)visual.ActualWidth, (int)visual.ActualHeight, 96, 96,
                System.Windows.Media.PixelFormats.Pbgra32);
            bmp.Render(visual);
            var png = new PngBitmapEncoder();
            png.Frames.Add(BitmapFrame.Create(bmp));
            using var stream = File.Create(preview);
            png.Save(stream);
            library.ShowPane("");
            library.Navigate(ResourcePageView.All);
        }
        library.SelectEntry(0, System.Windows.Input.ModifierKeys.None);
        Check(!model.Elements.OfType<CanvasImage>().Any(), "单击不应插入画布");
        wait(library.InsertAsync([library.Entries[0].Image!], destination));
        Check(vm.CurrentPage == view && model.Elements.OfType<CanvasImage>().Single().ResourceId == asset.Id,
            "资源管理器插入未复用图片");
        var original = new CanvasTable { ColumnWidths = [100], RowHeights = [40], Cells = [["人物"]] };
        CanvasClipboard.CopyTable(original);
        Check(tool.IsVisible && view.InsertResource(null), "画布端整表插入失败");
        var inserted = model.Elements.OfType<CanvasTable>().Single();
        Check(inserted.Id != original.Id && inserted.ColumnWidths != original.ColumnWidths, "表格未独立复制");
        var strip = window.MainTabStrip;
        var onStrip = strip.PointToScreen(new System.Windows.Point(32, 10));
        var below = strip.PointToScreen(new System.Windows.Point(strip.ActualWidth / 2, strip.ActualHeight + 48));
        Check(window.ShowDockHint(onStrip) && !window.ShowDockHint(below) &&
            !strip.OutsideDetachThreshold(new(10, strip.ActualHeight + 10)) &&
            strip.OutsideDetachThreshold(new(10, strip.ActualHeight + 48)), "停靠范围或分离缓冲区错误");
        var extraTabs = new List<ConceptCanvas.Tabs.TabItemModel>();
        for (int i = 0; i < 30; i++)
        {
            wait(vm.OpenPageAsync(PageDefinition.TestPage, $"多行标签滚动定位检查 · 长标题与重复内容 {i}"));
            extraTabs.Add(vm.TabManager.SelectedItem!);
        }
        wait(Task.CompletedTask);
        Move(MainWindow.HostPosition.Tab);
        Check(strip.Panel!.FirstDisplayRow > 0, "停靠资源页后未滚动到末尾");
        var docked = vm.TabManager.SelectedItem!;
        Check(window.ResourceTool == null && docked.Definition == PageDefinition.ResourceManager &&
            vm.CurrentPage is ResourcePageView && vm.TabManager.Count == originalCount + extraTabs.Count + 1, "浮窗未停靠");
        int countBefore = model.Elements.Count;
        wait(ResourcePageView.RunDragAsync(vm, async () =>
        {
            await vm.Navigation.SelectTabAsync(destination);
            return DragDropEffects.None;
        }));
        Check(vm.TabManager.SelectedItem == docked && model.Elements.Count == countBefore, "取消拖放未恢复资源页");
        var drop = new System.Windows.Point(119, 178);
        wait(ResourcePageView.RunDragAsync(vm, async () =>
        {
            await vm.Navigation.SelectTabAsync(destination);
            await window.Dispatcher.InvokeAsync(() => { }, System.Windows.Threading.DispatcherPriority.Loaded);
            Check(vm.CurrentPage == view && view.PlaceResource(new ResourceDrag(asset, null), drop),
                "从资源页拖放图片失败");
            return DragDropEffects.Copy;
        }));
        var imageDrop = model.Elements.OfType<CanvasImage>().Last();
        var actual = view.Camera.Transform(new System.Windows.Point(imageDrop.X + imageDrop.Width / 2,
            imageDrop.Y + imageDrop.Height / 2));
        Check(vm.TabManager.SelectedItem == destination && imageDrop.ResourceId == asset.Id &&
              (actual - drop).Length < .01 && model.Elements.Count == countBefore + 1, "图片落点或资源引用错误");
        var picture = view.World.Children.OfType<ImageElementView>().Single(i => i.Model == imageDrop);
        var sizeBefore = (picture.Width, picture.Height);
        wait(view.PreviewImageAsync(picture));
        var canvasPreview = window.OwnedWindows.OfType<ImagePreviewWindow>().Single();
        wait(canvasPreview.ShowImageAsync(0));
        Check(canvasPreview.Picture.Source != null && sizeBefore == (picture.Width, picture.Height),
            "预览未显示或改变了画布图片尺寸");
        canvasPreview.Close();
        Console.WriteLine("PASS  画布图片独立预览与原尺寸保护");
        wait(vm.Navigation.SelectTabAsync(docked));
        wait(window.MoveResourceAsync(MainWindow.HostPosition.Window, below));
        tool = window.ResourceTool!;
        Check(tool.IsVisible && vm.TabManager.SelectedItem == destination &&
            vm.TabManager.Count == originalCount + extraTabs.Count && strip.Panel.FirstDisplayRow == 0,
            "分离后未滚动到最近画布");
        foreach (var extra in extraTabs) wait(vm.Navigation.CloseTabAsync(extra));
        var savedCamera = view.Camera.Matrix;
        view.Camera.Matrix = new System.Windows.Media.Matrix(1.5, 0, 0, 1.5, 22, -38);
        Check(view.PlaceResource(new ResourceDrag(null, CanvasClipboard.TableCopy()), drop), "表格拖放失败");
        var copyDrop = model.Elements.OfType<CanvasTable>().Last();
        var tableCenter = view.Camera.Transform(new System.Windows.Point(copyDrop.X + 12 + copyDrop.ColumnWidths.Sum() / 2,
            copyDrop.Y + 12 + copyDrop.RowHeights.Sum() / 2));
        Check(copyDrop.Id != inserted.Id && (tableCenter - drop).Length < .01, "表格副本或缩放后的落点错误");
        view.Camera.Matrix = new System.Windows.Media.Matrix(.25, 0, 0, .25, 0, 0);
        Check(!view.PlaceResource(new ResourceDrag(null, CanvasClipboard.TableCopy()), drop), "低倍率错误放置表格");
        view.Camera.Matrix = savedCamera;
        Move(MainWindow.HostPosition.Tab);
        var existing = vm.TabManager.SelectedItem!;
        Move(MainWindow.HostPosition.Tab);
        Check(vm.TabManager.SelectedItem == existing && vm.TabManager.Count == originalCount + 1,
            "停靠产生重复标签");
        Move(MainWindow.HostPosition.Left);
        Check(vm.TabManager.Count == originalCount && window.LeftLibrary.IsVisible && window.ResourceTool == null,
            "左侧召回未释放标签");
        OpenTool();
        tool = window.ResourceTool!;
        Console.WriteLine("PASS  浮窗停靠、标签分离、复用、拖放落点、低倍率限制与取消恢复");
        tool.Close();
        Check(window.ResourceTool == null && vm.CurrentPage == view, "关闭浮窗影响画布");
        OpenTool();
        wait(Task.CompletedTask);
        Check(window.ResourceTool != tool && window.ResourceTool!.IsVisible, "关闭后无法重新打开浮窗");
        window.ResourceTool!.Close();
        wait(vm.Navigation.CloseTabAsync(destination));
        Console.WriteLine("PASS  资源浮窗独立、非模态、重复唤起、跟随画布、位置唯一、关闭重开");
        Console.WriteLine("PASS  资源入库、重复同名连线、并发解码、分级缓存、跨图引用、删除与重开");
    }
}
