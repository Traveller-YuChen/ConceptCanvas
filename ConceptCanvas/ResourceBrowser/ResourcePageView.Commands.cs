using ConceptCanvas.Dialogs;
using ConceptCanvas.CanvasEditor;
using ConceptCanvas.Shell;
using ConceptCanvas.Tabs;
using ConceptCanvas.Workspace;
using Microsoft.Win32;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;

namespace ConceptCanvas.ResourceManagement;

public partial class ResourcePageView
{
    private void AttachProjectMenu(Button card, ImageResource item)
    {
        var menu = PanelMenu.Create();
        var insert = PanelMenu.Item("插入到画布");
        menu.Items.Add(insert);
        menu.Opened += (_, _) =>
        {
            insert.Items.Clear();
            if (_shell == null) return;
            var picked = Entries.Where(entry => entry.Image != null && _selected.Contains(entry.Key))
                .Select(entry => entry.Image!).ToArray();
            if (!picked.Contains(item)) picked = [item];
            insert.Header = picked.Length > 1 ? $"插入 {picked.Length} 张图片到画布" : "插入到画布";
            foreach (var target in _shell.TabManager.Tabs.Where(t => t.Definition == PageDefinition.Canvas))
            {
                var action = PanelMenu.Item(target.Title);
                action.Click += async (_, _) => await InsertAsync(picked, target);
                insert.Items.Add(action);
            }
            insert.IsEnabled = insert.Items.Count > 0;
        };
        var project = _shell?.ProjectRoot;
        bool inProject = InProject;
        var add = PanelMenu.Item(project == null ? "请先打开项目文件夹" :
            inProject ? "编辑项目别名" : "添加到项目…", project != null);
        add.Click += async (_, _) =>
        {
            if (project == null || _shell?.ProjectRoot != project) return;
            EndNaming();
            var folders = _folders.Where(p => p.StartsWith(Project + "/")).Select(p => p[(Project.Length+1)..]).ToArray();
            var dialog = new ProjectReferenceWindow(project,item,inProject,folders) { Owner = Window.GetWindow(this) };
            var store = ResourceManager.Shared.Store;
            var before = store.ProjectSnapshot(project);
            if (dialog.ShowDialog() == true)
            {
                Record("编辑项目引用", store.ProjectChange(before,store.ProjectSnapshot(project)));
                await ReloadAsync("项目引用已保存。");
            }
        };
        menu.Items.Add(add);
        card.ContextMenu = menu;
    }

    private async void RemoveReferences(Entry[] entries)
    {
        if (_busy || _project is not string project) return;
        if (!ConfirmRemoval($"移除所选 {entries.Length} 处项目引用及附加信息？全局原图和画布保留。")) return;
        _busy = true;
        try
        {
            await ProjectEdit("移除图片引用",project,() => ResourceManager.Shared.Store.UnlinkImages(project,entries.Select(e => e.Image!).ToArray()));
            await ReloadAsync("已移除项目引用，全局文件和画布不变。");
        }
        catch (Exception ex) { Status.Text = ex.Message; }
        finally { _busy = false; }
    }

    private enum ImportAction { Advanced, Files, Directory, History, Duplicates, Ignored, Organize, ScanHere, ScanAll }
    private static readonly (ImportAction Action, string Title)[] ImportActions =
    [
        (ImportAction.Files, "导入文件…"), (ImportAction.Directory, "导入文件夹…"), (ImportAction.Advanced,"高级导入…"),
        (ImportAction.History, "导入历史"), (ImportAction.Duplicates, "重复资源"),
        (ImportAction.Ignored, "已忽略记录"),
        (ImportAction.Organize, "整理暂存批次…"),
        (ImportAction.ScanHere, "扫描当前位置…"), (ImportAction.ScanAll, "扫描全局库…")
    ];

    private void ImportFiles(object sender, RoutedEventArgs e)
    {
        var menu = PanelMenu.Create(Import);
        AddImportActions(menu,false);
        menu.IsOpen = true;
    }

    private bool CanImport(string path) => !_busy && !_importing && (path == Home || Writable(path));
    private bool _importing;

    private void AddImportActions(ContextMenu menu,bool maintenance)
    {
        foreach (var (action, title) in ImportActions)
        {
            bool tool = action is ImportAction.Duplicates or ImportAction.Ignored or ImportAction.ScanAll or ImportAction.ScanHere or ImportAction.Organize;
            if (maintenance != tool || action == ImportAction.Organize && Location != Pending ||
                action == ImportAction.ScanHere && !Writable(Location)) continue;
            if (action == ImportAction.History) menu.Items.Add(new Separator());
            var item = PanelMenu.Item(title, tool || action == ImportAction.History || CanImport(Location));
            item.Click += async (_, _) =>
            {
                try
                {
                    if (action == ImportAction.Organize)
                    {
                        var owner = Window.GetWindow(this);
                        if (MessageBox.Show(owner, "按原始导入时间整理系统管理的 Uncheck 图片？同名图片会自动编号，项目引用保留。",
                            "整理暂存批次", MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.No) != MessageBoxResult.Yes) return;
                        Import.IsEnabled = false;
                        try
                        {
                            var result = await ResourceManager.Shared.OrganizeAsync(CancellationToken.None);
                            await ReloadAsync(result.Summary);
                            if (result.Errors.Count > 0)
                                MessageBox.Show(owner, string.Join("\n", result.Errors.Take(8).Prepend(result.Summary)), "整理结果");
                        }
                        finally { Import.IsEnabled = true; }
                        return;
                    }
                    if (action == ImportAction.Ignored)
                    {
                        new ImportHistoryWindow(ResourceManager.Shared.Store) { Owner = Window.GetWindow(this) }.ShowDialog();
                        return;
                    }
                    if (action == ImportAction.History) { Navigate(ImportLog); return; }
                    if (action == ImportAction.Duplicates)
                    {
                        var store = ResourceManager.Shared.Store;
                        var history = await Task.Run(() => store.History(true));
                        new ImportHistoryWindow(store, history, true) { Owner = Window.GetWindow(this) }.ShowDialog();
                        return;
                    }
                    if (action is ImportAction.ScanHere or ImportAction.ScanAll)
                    {
                        bool current = action == ImportAction.ScanHere;
                        var scan = new BatchImportWindow(new([], current && InProject ? _project : null,
                            current && Writable(Location) ? Relative(Location) : "images", false, BrowserPreferences.Current),
                            [], true) { Owner = Window.GetWindow(this) };
                        scan.ShowDialog();
                        if (scan.Batch != null)
                            new ImportHistoryWindow(ResourceManager.Shared.Store,
                                [new(scan.Batch.Id, scan.Batch.Target, scan.Batch.Summary, true)], true) { Owner = Window.GetWindow(this) }.ShowDialog();
                        return;
                    }
                    string path = Location;
                    if (action == ImportAction.Advanced) { RunImport([],path,true); return; }
                    if (action == ImportAction.Directory)
                    {
                        var folders = new OpenFolderDialog { Multiselect=true,Title="选择导入文件夹" };
                        if (folders.ShowDialog(Window.GetWindow(this)) == true) RunImport(folders.FolderNames,path);
                    }
                    else
                    {
                        var files = new OpenFileDialog { DereferenceLinks=false, Multiselect=true,Filter="所有文件|*.*" };
                        if (files.ShowDialog(Window.GetWindow(this)) == true) RunImport(files.FileNames,path);
                    }
                }
                catch (Exception ex) { MessageBox.Show(Window.GetWindow(this), ex.Message, "资源导入"); }
            };
            menu.Items.Add(item);
        }
    }

    private void RunImport(string[] paths,string path,bool advanced=false,ImportPlan? retry=null,ImportItem[]? items=null)
    {
        if (_busy || _importing || retry == null && !CanImport(path)) return;
        try
        {
            var manager = ResourceManager.Shared;
            string? project = Virtual(path) ? _project : null;
            if (Virtual(path) && project == null || retry?.Project != null && retry.Project != _project)
                throw new System.IO.IOException("请先打开原项目。");
            var plan = retry ?? new ImportPlan(paths,project,path == Home ? "images" : Relative(path),false,
                BrowserPreferences.Current,Automatic:path == Home || project != null);
            var choices = _folders.Where(p => !Virtual(p)).Select(Relative).ToArray();
            var dialog = new BatchImportWindow(plan,choices) { Owner=Window.GetWindow(this) };
            if (advanced) dialog.ConfigureAdvanced(_folders.Where(Virtual).Select(Relative).ToArray());
            _importing=true;
            bool finished=false;
            dialog.Closed += (_,_) => { if (!finished) _importing=false; RefreshTools(); };
            dialog.Finished += async batch =>
            {
                finished=true;
                _importing=false;
                if (manager != ResourceManager.Shared) return;
                if (plan.Project == null || _project == plan.Project)
                    RecordBatch("批量导入",batch.Changes.ToArray(),BrowserPreferences.Current.PictureFolder);
                if (!IsLoaded) return;
                if (ArchiveHost.Content is ImportLogPane log) await log.ReloadAsync();
                await ReloadAsync(batch.Summary);
            };
            if (advanced) dialog.Show(); else dialog.StartNow(items);
        }
        catch (Exception ex) { _importing=false; Status.Text=ex.Message; }
    }

    internal async Task InsertAsync(ImageResource[] selection, TabItemModel target)
    {
        if (_shell is not { } shell || !shell.TabManager.Tabs.Contains(target)) return;
        try
        {
            if (shell.TabManager.SelectedItem != target)
            {
                await shell.Navigation.SelectTabAsync(target);
                await Dispatcher.InvokeAsync(() => { }, DispatcherPriority.Loaded);
            }
            if (shell.TabManager.SelectedItem != target || shell.CurrentPage is not CanvasPageView canvas) return;
            if (!canvas.InsertImages(selection))
                Status.Text = "请先结束当前画布操作。";
            else Status.Text = $"已插入「{target.Title}」";
        }
        catch (Exception ex) { Status.Text = "插入失败 · " + ex.Message; }
    }
}
