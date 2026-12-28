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
        File.WriteAllText(Path.Combine(folder, "说明.txt"), "忽略非图片");
        var prefs = new BrowserPreferences();
        ImportBatch Import(ImportPlan plan, Func<ImportConflict, Decision>? decide = null)
        {
            var task = manager.ImportBatchAsync(plan, decide ?? (_ => throw new Exception("意外冲突")), CancellationToken.None);
            wait(task);
            return task.Result;
        }
        var first = Import(new([folder], null, "images", false, prefs));
        Check(first.Items.Count == 3 && first.Items.Count(i => i.Result == "导入") == 2 &&
            first.Items.Count(i => i.Result == "失败") == 1 && first.Items.Count(i => i.Match != "") == 1 &&
            store.ListImages().Any(i => i.RelativePath.Contains("子目录")), "层级、异名重复或失败统计错误");
        var flatten = Import(new([folder], null, "images/平铺", true, prefs));
        Check(flatten.Items.Count(i => i.Result == "导入") == 2 &&
            store.ListImages().Count(i => Path.GetDirectoryName(i.RelativePath) == Path.Combine("images","平铺")) == 2, "目录未展平");
        var auto = Import(new([a], null, "images", false, prefs with { DuplicateMode = 2 }));
        Check(auto.Items.Single().Result == "导入", "多候选不应自动合并");
        var recursive = Import(new([b], null, "images/导入样本", false, prefs with { GlobalDeep = true, GlobalContent = true }),
            c => c.Kind == "内容唯一" && c.CanReuse ? new(ImportChoice.Reuse) : new(ImportChoice.Cancel));
        Check(recursive.Items.Single().Result == "复用", "递归内容唯一检查错误");
        var rename = Import(new([a,a], null, "images", false, prefs), c => new(ImportChoice.Rename, c.Suggested, true));
        Check(rename.Items.All(i => i.Result == "导入") && store.ListImages().Any(i => i.Name == "港口 (3).png"), "批量自动编号失败");
        var cancel = Import(new([b,a,a], null, "images", false, prefs), _ => new(ImportChoice.Cancel));
        Check(cancel.State == "已取消" && cancel.Items[0].Result == "导入" &&
            store.ReadItems(store.History().First().Id).Count(i => i.Result == "未执行") == 2, "取消批次丢失进度");
        Console.WriteLine("PASS  目录保留与展平、批次历史、静默重复、递归唯一、自动编号及取消");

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
        using (var db = new Sqlite(Path.Combine(manager.Root, "resources.db")))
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
            File.ReadAllBytes(Directory.GetFiles(Path.Combine(manager.Root, "RecycleBin")).Single()).SequenceEqual(File.ReadAllBytes(a)) &&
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
        history.Close();
        using (var legacy = new Sqlite(Path.Combine(manager.Root, "resources.db")))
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
        store.Transfer(null, a, "images/定稿/立绘", "设定", moved, false);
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
        CheckImports(file, wait);
        var another = asset with { Alias = "下一张" };
        var previewWindow = new ImagePreviewWindow([asset, another], asset) { Opacity = 0 };
        previewWindow.Show();
        wait(previewWindow.ShowImageAsync(1));
        Check(previewWindow.Picture.Source != null && previewWindow.Title.Contains("下一张") &&
            previewWindow.Previous.IsEnabled && !previewWindow.Next.IsEnabled && window.IsEnabled, "预览切换错误");
        previewWindow.Close();
        Console.WriteLine("PASS  独立图片预览、相邻切换与边界");
        var isolated = new MainWindowViewModel();
        var browser = new ResourcePageView();
        var host = new Window { Content = browser, DataContext = isolated, Opacity = 0, ShowInTaskbar = false };
        host.Show();
        wait(browser.ReloadAsync());
        Check(browser.Location == ResourcePageView.Home, "首次打开应进入资源主页");
        browser.Navigate(ResourcePageView.Global);
        browser.Navigate(ResourcePageView.Global + "/images");
        host.UpdateLayout();
        var selectedNode = (System.Windows.Controls.TreeViewItem)browser.Tree.SelectedItem;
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
        Check(browser.Location == ResourcePageView.Global, "后退失败");
        Click(browser.Forward);
        Check(browser.Entries.Single().Image?.Id == asset.Id, "前进没有恢复图片目录");
        browser.SelectEntry(0, System.Windows.Input.ModifierKeys.None);
        Check(browser.Snapshot().Selected.Length == 1 && browser.TargetCanvas == null &&
            isolated.TabManager.Count == 0, "无画布时选择图片错误");
        wait(isolated.OpenPageAsync(PageDefinition.Canvas, "临时画布"));
        Check(browser.TargetCanvas != null, "打开画布后目标不可用");
        wait(isolated.Navigation.CloseTabAsync(isolated.TabManager.SelectedItem!));
        Check(browser.TargetCanvas == null && browser.Entries.Count == 1, "关闭最后画布影响浏览");
        var projectA = Path.GetFullPath("项目甲");
        manager.Store.Link(projectA, asset.Id, "人物/主角", "沈岚");
        manager.Store.Annotate(null, asset, Annotation.Parse("人物/侠客,白塔", "原图简介"));
        manager.Store.Annotate(projectA, manager.Store.ListImages(projectA).Single(), Annotation.Parse("主角", "甲的备注"));
        manager.Store.Pin(projectA, "人物/主角", true);
        isolated.SetProject(projectA);
        wait(browser.ReloadAsync());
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
        using (var db = new Sqlite(Path.Combine(manager.Root, "resources.db")))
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
        var item = browser.Entries.Single();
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
        wait(browser.TransferAsync([browser.Entries.Single()], ResourcePageView.Global, false));
        Check(browser.Location == "全局资源库/images" && browser.Snapshot().Selected.Length == 1 &&
            File.Exists(stored), "项目拖回全局应只定位原图");
        Console.WriteLine("PASS  跨库粘贴、剪切项目引用与定位原图");
        browser.Navigate(ResourcePageView.Home);
        host.Close();
        Console.WriteLine("PASS  项目库浏览、位置恢复与项目切换");
        Console.WriteLine("PASS  无画布浏览图片、打开及关闭最后一张画布");
        string Scalar(string sql)
        {
            using var db = new Sqlite(Path.Combine(manager.Root, "resources.db"));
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
        File.Delete(Path.Combine(manager.Root, "resources.db"));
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
        manager.CopyTable(original);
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
        wait(vm.Navigation.SelectTabAsync(docked));
        wait(window.MoveResourceAsync(MainWindow.HostPosition.Window, below));
        tool = window.ResourceTool!;
        Check(tool.IsVisible && vm.TabManager.SelectedItem == destination &&
            vm.TabManager.Count == originalCount + extraTabs.Count && strip.Panel.FirstDisplayRow == 0,
            "分离后未滚动到最近画布");
        foreach (var extra in extraTabs) wait(vm.Navigation.CloseTabAsync(extra));
        var savedCamera = view.Camera.Matrix;
        view.Camera.Matrix = new System.Windows.Media.Matrix(1.5, 0, 0, 1.5, 22, -38);
        Check(view.PlaceResource(new ResourceDrag(null, manager.TableCopy()), drop), "表格拖放失败");
        var copyDrop = model.Elements.OfType<CanvasTable>().Last();
        var tableCenter = view.Camera.Transform(new System.Windows.Point(copyDrop.X + 12 + copyDrop.ColumnWidths.Sum() / 2,
            copyDrop.Y + 12 + copyDrop.RowHeights.Sum() / 2));
        Check(copyDrop.Id != inserted.Id && (tableCenter - drop).Length < .01, "表格副本或缩放后的落点错误");
        view.Camera.Matrix = new System.Windows.Media.Matrix(.25, 0, 0, .25, 0, 0);
        Check(!view.PlaceResource(new ResourceDrag(null, manager.TableCopy()), drop), "低倍率错误放置表格");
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
