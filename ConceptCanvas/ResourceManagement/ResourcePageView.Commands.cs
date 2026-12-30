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
        add.Click += (_, _) =>
        {
            if (_shell?.ProjectRoot != project) return;
            NamePanel.Visibility = Visibility.Collapsed;
            LinkTitle.Text = item.Caption;
            LinkForm.Tag = item;
            VirtualPath.Text = item.Folder;
            VirtualPath.IsReadOnly = inProject;
            Alias.Text = item.Alias;
            LinkForm.Visibility = Visibility.Visible;
            if (inProject) Alias.Focus(); else VirtualPath.Focus();
        };
        menu.Items.Add(add);
        if (inProject && project != null)
        {
            var remove = PanelMenu.Item("移除项目引用（保留原图）");
            remove.Click += async (_, _) =>
            {
                if (_shell?.ProjectRoot != project) return;
                try
                {
                    LinkForm.Visibility = Visibility.Collapsed;
                    await Task.Run(() => ResourceManager.Shared.Store.Unlink(project, item.Id, item.Folder));
                    await ReloadAsync("已移除项目引用，全局文件和画布不变。");
                }
                catch (Exception ex) { MessageBox.Show(Window.GetWindow(this), ex.Message, "移除失败"); }
            };
            menu.Items.Add(remove);
        }
        card.ContextMenu = menu;
    }

    private void CancelLink(object sender, RoutedEventArgs e) => LinkForm.Visibility = Visibility.Collapsed;

    private async void SaveLink(object sender, RoutedEventArgs e)
    {
        if (_shell?.ProjectRoot is not string project || LinkForm.Tag is not ImageResource item) return;
        string folder = VirtualPath.Text, alias = Alias.Text;
        bool edit = VirtualPath.IsReadOnly;
        try
        {
            await Task.Run(() => ResourceManager.Shared.Store.Link(project, item.Id, folder, alias, edit));
            LinkForm.Visibility = Visibility.Collapsed;
            await ReloadAsync("项目引用已保存。");
        }
        catch (Exception ex) { MessageBox.Show(Window.GetWindow(this), ex.Message, "添加失败"); }
    }

    private enum ImportAction { Files, Directory, History, Duplicates, Ignored, Recycle, Organize, ScanHere, ScanAll }
    private static readonly (ImportAction Action, string Title)[] ImportActions =
    [
        (ImportAction.Files, "导入图片…"), (ImportAction.Directory, "导入目录…"),
        (ImportAction.History, "导入历史"), (ImportAction.Duplicates, "重复资源"),
        (ImportAction.Ignored, "已忽略记录"), (ImportAction.Recycle, "回收站…"),
        (ImportAction.Organize, "整理 Uncheck…"),
        (ImportAction.ScanHere, "扫描当前位置…"), (ImportAction.ScanAll, "扫描全局库…")
    ];

    private void ImportFiles(object sender, RoutedEventArgs e)
    {
        var menu = PanelMenu.Create(Import);
        foreach (var (action, title) in ImportActions)
        {
            var item = PanelMenu.Item(title);
            item.Click += async (_, _) =>
            {
                try
                {
                    if (action == ImportAction.Organize)
                    {
                        var owner = Window.GetWindow(this);
                        if (MessageBox.Show(owner, "按原始导入时间整理系统管理的 Uncheck 图片？同名图片会自动编号，项目引用保留。",
                            "整理 Uncheck", MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.No) != MessageBoxResult.Yes) return;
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
                    if (action == ImportAction.Recycle)
                    {
                        new RecycleWindow(ResourceManager.Shared) { Owner = Window.GetWindow(this) }.ShowDialog();
                        return;
                    }
                    if (action == ImportAction.Ignored)
                    {
                        new ImportHistoryWindow(ResourceManager.Shared.Store) { Owner = Window.GetWindow(this) }.ShowDialog();
                        return;
                    }
                    if (action is ImportAction.History or ImportAction.Duplicates)
                    {
                        var store = ResourceManager.Shared.Store;
                        bool duplicates = action == ImportAction.Duplicates;
                        var history = await Task.Run(() => store.History(duplicates));
                        new ImportHistoryWindow(store, history, duplicates) { Owner = Window.GetWindow(this) }.ShowDialog();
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
                    string[] paths;
                    if (action == ImportAction.Directory)
                    {
                        var folders = new OpenFolderDialog { Multiselect = true, Title = "选择导入目录" };
                        if (folders.ShowDialog(Window.GetWindow(this)) != true) return;
                        paths = folders.FolderNames;
                    }
                    else
                    {
                        var files = new OpenFileDialog { Multiselect = true, Filter = "图片|*.png;*.jpg;*.jpeg;*.bmp" };
                        if (files.ShowDialog(Window.GetWindow(this)) != true) return;
                        paths = files.FileNames;
                    }
                    var project = InProject ? _project : null;
                    string folder = Writable(Location) ? Relative(Location) : "images";
                    var choices = await Task.Run(() => ResourceManager.Shared.Store.Folders(null));
                    var dialog = new BatchImportWindow(new(paths, project, folder, false, BrowserPreferences.Current),
                        choices) { Owner = Window.GetWindow(this) };
                    Import.IsEnabled = false;
                    try { dialog.ShowDialog(); }
                    finally { Import.IsEnabled = true; }
                    if (dialog.Batch == null || !IsLoaded) return;
                    await ReloadAsync();
                    if (project == null) Navigate(Global + "/" + dialog.Storage);
                    Status.Text = dialog.Batch.Summary;
                }
                catch (Exception ex) { MessageBox.Show(Window.GetWindow(this), ex.Message, "资源导入"); }
            };
            menu.Items.Add(item);
        }
        menu.IsOpen = true;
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
            var center = new System.Windows.Point(canvas.Viewport.ActualWidth / 2, canvas.Viewport.ActualHeight / 2);
            int placed = 0;
            foreach (var image in selection)
            {
                if (!canvas.PlaceResource(new ResourceDrag(image, null), center)) break;
                center.Offset(24, 24);
                placed++;
            }
            if (placed != selection.Length)
                Status.Text = "请先结束当前画布操作。";
            else Status.Text = $"已插入「{target.Title}」";
        }
        catch (Exception ex) { Status.Text = "插入失败 · " + ex.Message; }
    }
}
