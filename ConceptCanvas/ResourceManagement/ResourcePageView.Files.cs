using ConceptCanvas.Dialogs;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;

namespace ConceptCanvas.ResourceManagement;

public partial class ResourcePageView
{
    internal record ClipboardItems(string? ProjectRoot, Entry[] Entries, bool Cut);
    private static ClipboardItems? _clipboard;
    private static bool _pasting;
    private Entry? _renaming;
    private string _destination = "";
    private bool _busy;

    internal static bool Virtual(string path) => path == Project || path.StartsWith(Project + "/");
    private static bool Writable(string path) => Virtual(path) || path == Global || path.StartsWith(Global + "/");
    private static bool Mutable(Entry entry) => entry.Image != null ||
        Writable(entry.Path) && entry.Path != Project && entry.Path != Global && entry.Path != Global + "/images";
    private static string Relative(string path) => path switch
    {
        Project => "",
        Global => "images",
        _ when path.StartsWith(Global + "/") || path.StartsWith(Project + "/") => path[(path.IndexOf('/') + 1)..],
        _ => throw new IOException("请选择全局或项目目录。")
    };

    private Entry[] SelectedEntries() => Entries.Where(i => _selected.Contains(i.Key)).ToArray();

    private void FileMenu(object sender, RoutedEventArgs e) =>
        ShowCommands((Button)sender, Location, SelectedEntries());

    private void ShowCommands(FrameworkElement owner, string path, Entry[] entries)
    {
        var menu = PanelMenu.Create(owner);
        AddCommands(menu, path, entries);
        menu.IsOpen = true;
    }

    private void AddCommands(ContextMenu menu, string path, Entry[] entries)
    {
        void ActionItem(string label, string key, bool available, Action action)
        {
            var item = PanelMenu.Item(label, available && !_busy, key);
            item.Click += (_, _) => action();
            menu.Items.Add(item);
        }
        if (Writable(path) && (entries.Length == 0 || entries.Length == 1 && entries[0].Image == null))
        {
            bool pinned = IsPinned(path);
            ActionItem(pinned ? "取消固定" : "固定到快捷访问", "", true, () => PinFolder(path, !pinned));
        }
        if (entries.Length == 1 && entries[0].Image != null)
        {
            ActionItem("属性", "", true, () => ShowPane("详情"));
            ActionItem("预览", "Enter", true, () => PreviewImage(entries[0]));
        }
        if (menu.Items.Count > 0) menu.Items.Add(new Separator());
        foreach (var command in FileCommands(path, entries))
            ActionItem(command.Label, command.Shortcut, command.Enabled, command.Execute);
        if (entries.Length == 1 && entries[0].Image != null && Virtual(entries[0].Path))
            ActionItem("定位全局原图", "", true, () => Locate(entries[0].Image!));
    }

    private record FileCommand(string Label, Key Key, ModifierKeys Modifiers, bool Enabled, Action Execute)
    {
        internal string Shortcut => (Modifiers.HasFlag(ModifierKeys.Control) ? "Ctrl+" : "") +
            (Modifiers.HasFlag(ModifierKeys.Shift) ? "Shift+" : "") + Key;
    }

    private IEnumerable<FileCommand> FileCommands(string path, Entry[] entries)
    {
        bool valid = entries.Length > 0 && entries.All(Mutable);
        const ModifierKeys ctrl = ModifierKeys.Control;
        yield return new("新建子库", Key.N, ctrl | ModifierKeys.Shift, Writable(path), () => AskName(path, null));
        yield return new("复制", Key.C, ctrl, valid, () => CaptureEntries(entries, false));
        yield return new("剪切", Key.X, ctrl, valid, () => CaptureEntries(entries, true));
        yield return new("粘贴到此处", Key.V, ctrl, Writable(path) && _clipboard != null, () => PasteEntries(path));
        yield return new("重命名", Key.F2, ModifierKeys.None, valid && entries.Length == 1,
            () => AskName(ParentPath(entries[0].Path), entries[0]));
        if (entries.Length > 0 && entries.All(i => i.Image != null && i.Path.StartsWith(Global + "/")))
            yield return new("移入资源回收站…", Key.Delete, ModifierKeys.None, true, () => TrashImages(entries));
    }

    private async void TrashImages(Entry[] entries)
    {
        if (_busy) return;
        _busy = true;
        try
        {
            var manager = ResourceManager.Shared;
            var images = entries.Select(i => i.Image!).ToArray();
            if (images.Any(i => ResourceDrafts.HasPending(i.Id)))
            {
                Status.Text = "请先保存所选图片的属性草稿。";
                return;
            }
            var plans = await Task.Run(() => manager.Store.PlanTrash(images));
            if (!IsLoaded || new TrashWindow(plans) { Owner = Window.GetWindow(this) }.ShowDialog() != true) return;
            if (images.Any(i => ResourceDrafts.HasPending(i.Id))) throw new IOException("属性草稿有变化，请先保存。");
            await manager.TrashAsync(plans);
            if (IsLoaded) await ReloadAsync($"已将 {plans.Length} 张图片移入资源回收站。");
        }
        catch (Exception ex) { Status.Text = "移入回收站失败 · " + ex.Message; }
        finally { _busy = false; }
    }

    private bool HandleFileKey(Key key)
    {
        var command = FileCommands(Location, SelectedEntries())
            .FirstOrDefault(c => c.Key == key && c.Modifiers == Keyboard.Modifiers);
        if (command == null || !command.Enabled || _busy) return false;
        command.Execute();
        return true;
    }

    internal void CaptureEntries(Entry[] entries, bool cut)
    {
        _clipboard = new(_project, entries, cut);
        Status.Text = $"{(cut ? "已剪切" : "已复制")} {entries.Length} 项，选择目标目录后粘贴。";
    }

    private async void PasteEntries(string path) => await PasteAsync(path);

    internal async Task PasteAsync(string path)
    {
        var data = _clipboard;
        if (data == null || _busy || _pasting || !Writable(path)) return;
        if (data.Cut && data.Entries.Any(entry => Virtual(entry.Path) != Virtual(path)))
        {
            const string message = "全局库与项目库之间不能剪切。请改用复制，原位置的内容会保留。";
            Status.Text = message;
            if (BrowserPreferences.Current.WarnCrossLibraryCut)
            {
                if (Window.GetWindow(this) is { } owner)
                    MessageBox.Show(owner, message, "无法剪切粘贴", MessageBoxButton.OK, MessageBoxImage.Information);
                else MessageBox.Show(message, "无法剪切粘贴", MessageBoxButton.OK, MessageBoxImage.Information);
            }
            return;
        }
        _pasting = true;
        try { await TransferAsync(data.Entries, path, !data.Cut, clipboard: data); }
        finally { _pasting = false; }
    }

    private void AskName(string path, Entry? entry)
    {
        _destination = path;
        _renaming = entry;
        LinkForm.Visibility = Visibility.Collapsed;
        NamePrompt.Text = entry == null ? "新建子库 · " + path : "重命名 · " + entry.Label;
        NewName.Text = entry?.Label ?? "";
        NamePanel.Visibility = Visibility.Visible;
        NewName.Focus();
        NewName.SelectAll();
    }

    private void CancelName(object sender, RoutedEventArgs e) => NamePanel.Visibility = Visibility.Collapsed;

    private void NameKey(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter) ConfirmName(sender, e);
        else if (e.Key == Key.Escape) CancelName(sender, e);
        else return;
        e.Handled = true;
    }

    private async void ConfirmName(object sender, RoutedEventArgs e)
    {
        if (_busy) return;
        var name = NewName.Text.Trim();
        var path = _destination;
        var entry = _renaming;
        if (entry != null)
        {
            if (await TransferAsync([entry], entry.Image == null ? path : entry.Path, false, name))
                CancelName(sender, e);
            return;
        }
        _busy = true;
        try
        {
            var project = Virtual(path) ? _project ?? throw new IOException("请先打开项目。") : null;
            await Task.Run(() => ResourceManager.Shared.Store.CreateFolder(project, Relative(path), name));
            CancelName(sender, e);
            await ReloadAsync("已创建 · " + name);
            if (path == Global && Location == Global) Navigate(Global + "/images");
        }
        catch (Exception ex) { Status.Text = ex.Message; }
        finally { _busy = false; }
    }

    private void Locate(ImageResource image)
    {
        var entry = _files.FirstOrDefault(f => !Virtual(f.Path) && f.Image?.Id == image.Id);
        if (entry == null) { Status.Text = "找不到全局原图。"; return; }
        _filters.Clear();
        Navigate(entry.Path);
        int index = Entries.IndexOf(entry);
        if (index < 0) return;
        SelectEntry(index, ModifierKeys.None);
        Scroll.ScrollToVerticalOffset(Bounds(index).Y - 3);
    }

    internal async Task<bool> TransferAsync(Entry[] entries, string path, bool copy, string? rename = null, ClipboardItems? clipboard = null)
    {
        if (_busy || !Writable(path) || entries.Length == 0 || !entries.All(Mutable)) return false;
        if (clipboard == null && !Virtual(path) && entries.Any(i => Virtual(i.Path)))
        {
            if (entries.Length == 1 && entries[0].Image is { } original) Locate(original);
            else Status.Text = "请选中单张项目图片以定位原图。";
            return false;
        }
        var project = _project;
        if (project == null && Virtual(path)) return false;
        string? origin = clipboard == null ? project : clipboard.ProjectRoot;
        if (origin == null && entries.Any(i => Virtual(i.Path))) return false;
        int completed = 0;
        ImportBatch? batch = null;
        _busy = true;
        try
        {
            var manager = ResourceManager.Shared;
            Decision Ask(ImportConflict conflict) => Dispatcher.Invoke(() =>
            {
                var dialog = new ImportConflictWindow(conflict) { Owner = Window.GetWindow(this) };
                dialog.ShowDialog();
                return dialog.Result;
            });
            if (!Virtual(path) && entries.Any(e => Virtual(e.Path)))
            {
                var sources = entries.Where(e => Virtual(e.Path)).Select(e => (Relative(e.Path), e.Image?.Id)).ToArray();
                batch = await manager.CopyOriginalsAsync(origin!, sources, Relative(path), Ask);
            }
            bool success = batch == null || batch.State != "已取消" && !batch.Items.Any(i => i.Result == "失败");
            if (success)
            {
                await Task.Run(() =>
                {
                    foreach (var entry in entries)
                    {
                        if (batch != null && Virtual(entry.Path)) continue;
                        manager.Store.Transfer(Virtual(entry.Path) ? origin : null, Virtual(path) ? project : null,
                            Relative(entry.Path), Relative(path), entry.Image, copy || clipboard == null && Virtual(entry.Path) != Virtual(path), rename);
                        completed++;
                    }
                });
            }
            if (_project == project)
            {
                if (origin == project && entries.Length == 1 && entries[0].Image == null && !copy &&
                    (Location == entries[0].Path || Location.StartsWith(entries[0].Path + "/")) &&
                    Virtual(entries[0].Path) == Virtual(path))
                {
                    string parent = path == Global ? Global + "/images" : path;
                    Location = parent + "/" + (rename ?? entries[0].Label) + Location[entries[0].Path.Length..];
                }
                await ReloadAsync(batch?.Summary ?? $"已完成 {completed} 项");
                if (path == Global && Location == Global) Navigate(Global + "/images");
            }
            return success;
        }
        catch (Exception ex)
        {
            if (_project == project) await ReloadAsync($"已完成 {completed} 项，操作停止 · {ex.Message}");
            return false;
        }
        finally
        {
            if (clipboard?.Cut == true && ReferenceEquals(clipboard, _clipboard) && completed > 0)
                _clipboard = completed == entries.Length ? null : clipboard with { Entries = entries[completed..] };
            _busy = false;
        }
    }

    private void AttachDestination(FrameworkElement target, Func<string> path)
    {
        target.AllowDrop = true;
        target.DragOver += (_, e) =>
        {
            if (ResourceDrag.Read(e.Data)?.Entry is not { } entry) return;
            string destination = path();
            bool copy = e.KeyStates.HasFlag(DragDropKeyStates.ControlKey) || Virtual(entry.Path) != Virtual(destination);
            e.Effects = !Writable(destination) || _busy ? DragDropEffects.None :
                copy ? DragDropEffects.Copy : DragDropEffects.Move;
            e.Handled = true;
        };
        target.Drop += async (_, e) =>
        {
            if (ResourceDrag.Read(e.Data)?.Entry is not { } entry) return;
            e.Handled = true;
            bool copy = e.KeyStates.HasFlag(DragDropKeyStates.ControlKey);
            string destination = path();
            e.Effects = copy || Virtual(entry.Path) != Virtual(destination) ? DragDropEffects.Copy : DragDropEffects.Move;
            await TransferAsync([entry], destination, copy);
        };
    }

    private void PreviewImage(Entry entry)
    {
        var images = Entries.Where(i => i.Image != null && i.Path == entry.Path).Select(i => i.Image!).ToArray();
        if (entry.Image == null || !images.Contains(entry.Image)) return;
        var host = Window.GetWindow(this);
        new ImagePreviewWindow(images, entry.Image) { Owner = host.Owner ?? host }.Show();
    }
}
