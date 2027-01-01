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
    [System.Runtime.InteropServices.DllImport("user32.dll")]
    private static extern uint GetClipboardSequenceNumber();
    private static uint _clipboardVersion;
    private static ClipboardItems? CurrentClipboard => _clipboardVersion == GetClipboardSequenceNumber() ? _clipboard : null;
    private static bool HasFiles()
    {
        try { return CurrentClipboard == null && Clipboard.ContainsFileDropList(); }
        catch (System.Runtime.InteropServices.COMException) { return false; }
    }
    private static bool _pasting;
    private Entry? _renaming;
    private string _destination = "";
    private bool _busy
    {
        get => _working;
        set { _working = value; RefreshTools(); }
    }
    private bool _working;

    internal static bool Virtual(string path) => path == Project || path.StartsWith(Project + "/");
    private static bool Writable(string path) => Virtual(path) || path == Global || path.StartsWith(Global + "/");
    private static bool Mutable(Entry entry) => entry.Text != null || entry.Image != null || entry.Folder &&
        Writable(entry.Path) && entry.Path != Project && entry.Path != Global;
    private static string Relative(string path) => path switch
    {
        Project => "",
        Global => "images",
        _ when path.StartsWith(Global + "/") => "images/" + path[(Global.Length + 1)..],
        _ when IsPending(path) => "images/Uncheck" + path[Pending.Length..],
        _ when path.StartsWith(Project + "/") => path[(path.IndexOf('/') + 1)..],
        _ => throw new IOException("请选择全局或项目目录。")
    };

    private Entry[] SelectedEntries() => Entries.Where(i => _selected.Contains(i.Key)).ToArray();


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
        if (entries.Length == 0 && (path == Home || Writable(path))) AddImportActions(menu,false);
        if (entries.Length == 1 && entries[0].Folder) path = entries[0].Path;
        if (Writable(path) && (entries.Length == 0 || entries.Length == 1 && entries[0].Folder))
        {
            bool pinned = IsPinned(path);
            ActionItem(pinned ? "取消固定" : "固定到快速访问", "", true, () => PinFolder(path, !pinned));
        }
        if (entries.Length == 1 && !entries[0].Folder)
        {
            ActionItem("打开方式…","",true,() => ShowFile(entries[0],false));
            ActionItem("在文件资源管理器中显示","",true,() => ShowFile(entries[0],true));
        }
        if (entries.Length == 1 && entries[0].Image != null)
        {
            ActionItem("属性", "", true, () => ShowPane("详情"));
            ActionItem("预览", "Enter", true, () => PreviewImage(entries[0]));
        }
        if (entries.Length == 1 && entries[0].Image == null)
            ActionItem("详细信息","",true,() => ShowPane("详情"));
        if (menu.Items.Count > 0) menu.Items.Add(new Separator());
        foreach (var command in FileCommands(path, entries))
        {
            if (command.Key != Key.N) ActionItem(command.Label, command.Shortcut, command.Enabled, command.Execute);
            else
            {
                var create = PanelMenu.Item("新建",command.Enabled && !_busy);
                AddNewItems(create.Items,path);
                menu.Items.Add(create);
            }
        }
        if (Searching && entries.Length == 1)
            ActionItem("打开所在目录","",true,() => RevealResult(entries[0]));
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
        yield return new("粘贴到此处", Key.V, ctrl, (Writable(path) && CurrentClipboard != null || CanImport(path) && HasFiles()), () => PasteEntries(path));
        yield return new("重命名", Key.F2, ModifierKeys.None, valid && entries.Length == 1 && !IsPending(entries[0].Path),
            () => AskName(entries[0].Folder ? ParentPath(entries[0].Path) : entries[0].Path, entries[0]));
        if (entries.Length == 1 && entries[0].Folder && valid)
            yield return new("删除子库…",Key.Delete,ModifierKeys.None,true,() => DeleteFolder(entries[0]));
        if (entries.Length == 1 && entries[0].Text != null)
            yield return new(Virtual(entries[0].Path) ? "移除项目引用…" : "移入回收站…",Key.Delete,ModifierKeys.None,true,() => DeleteText(entries[0]));
        if (entries.Length > 0 && entries.All(i => i.Image != null && Virtual(i.Path)))
            yield return new("移除项目引用（保留原图）",Key.Delete,ModifierKeys.None,true,() => RemoveReferences(entries));
        if (entries.Length > 0 && entries.All(i => i.Image != null && !Virtual(i.Path)))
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
            Record("删除图片",manager.Store.ArchiveChange(false,plans));
            if (IsLoaded) await ReloadAsync($"已将 {plans.Length} 张图片移入资源回收站。");
        }
        catch (Exception ex) { Status.Text = "移入回收站失败 · " + ex.Message; }
        finally { _busy = false; }
    }

    internal bool HandleFileKey(Key key, Entry[]? target = null, ModifierKeys? modifiers = null)
    {
        var command = FileCommands(Location, target ?? SelectedEntries())
            .FirstOrDefault(c => c.Key == key && c.Modifiers == (modifiers ?? Keyboard.Modifiers));
        if (command == null || !command.Enabled || _busy) return false;
        command.Execute();
        return true;
    }

    internal void CaptureEntries(Entry[] entries, bool cut)
    {
        _clipboardVersion = GetClipboardSequenceNumber();
        _clipboard = new(_project, entries, cut);
        RefreshTools();
        Status.Text = $"{(cut ? "已剪切" : "已复制")} {entries.Length} 项，选择目标目录后粘贴。";
    }

    private async void PasteEntries(string path) => await PasteAsync(path);

    internal async Task PasteAsync(string path)
    {
        var data = CurrentClipboard;
        if (data == null && CanImport(path) && HasFiles())
        {
            try { RunImport(Clipboard.GetFileDropList().Cast<string>().ToArray(),path); }
            catch (Exception ex) { Status.Text=ex.Message; }
            return;
        }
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

    internal readonly TextBox NewName = new() { Padding = new Thickness(3), Height = 32,
        TextAlignment = TextAlignment.Center, VerticalContentAlignment = VerticalAlignment.Center };
    private string _extension = "";
    private int _slot = -1;
    private bool Creating => _slot >= 0 && _renaming == null;

    private void NewMenu(Button owner)
    {
        var menu = PanelMenu.Create(owner);
        AddNewItems(menu.Items,Location);
        menu.IsOpen = true;
    }

    private void AddNewItems(ItemCollection items,string path)
    {
        foreach (var (title,ext) in new[] { ("子库",""),("Markdown 文档  (.md)",".md"),("纯文本文件  (.txt)",".txt") })
        {
            var item = PanelMenu.Item(title,Writable(path) && !_busy,ext == "" ? "Ctrl+Shift+N" : "");
            item.Click += (_,_) => AskName(path,null,ext);
            items.Add(item);
        }
    }

    internal void AskName(string path, Entry? entry, string extension = "")
    {
        if (_busy || !Writable(path)) return;
        EndNaming();
        if (entry == null && Location != path || entry != null && !Entries.Contains(entry)) Navigate(path);
        if (entry == null)
        {
            Search.Clear();
            _filters.Clear();
            _type = null;
            Display();
        }
        _slot = entry == null ? 0 : Entries.IndexOf(entry);
        if (_slot < 0) return;
        _destination = path;
        _extension = extension;
        _renaming = entry;
        string stem = extension == "" ? "新建子库" : "新建文档";
        string candidate = stem + extension;
        for (int i=2; Entries.Any(e => e.Label.Equals(candidate,StringComparison.OrdinalIgnoreCase)); i++)
            candidate = $"{stem} ({i}){extension}";
        NewName.Text = entry?.Label ?? candidate;
        NewName.Style = (Style)FindResource("PanelInput");
        NewName.PreviewKeyDown -= NameKey;
        NewName.PreviewKeyDown += NameKey;
        NewName.ToolTip = "Enter 确认，Esc 取消";
        Empty.Visibility = Visibility.Collapsed;
        ClearCards();
        LayoutCards();
        Scroll.ScrollToVerticalOffset(_slot / _columns * _cellHeight);
        Cards.UpdateLayout();
        NewName.Focus();
        int suffix = entry?.Text != null ? entry.Extension.Length : extension.Length;
        NewName.Select(0,NewName.Text.Length - suffix);
        Dispatcher.InvokeAsync(() =>
        {
            if (_slot >= 0 && !_busy && NewName.IsVisible && !NewName.IsKeyboardFocused)
            {
                NewName.Focus();
                NewName.Select(0,Math.Max(0,NewName.Text.Length - suffix));
            }
        }, System.Windows.Threading.DispatcherPriority.Input);
    }

    private void PositionName()
    {
        if (_slot < 0) return;
        var rect = SlotBounds(_slot);
        if (Creating)
        {
            if (_draftIcon == null)
            {
                _draftIcon = Glyph(_extension == "" ? "\uE838" : "\uE8A5",_list ? 25 : 44);
                _draftIcon.SetResourceReference(ForegroundProperty,"Brush.TabHighlight");
            }
            if (!Cards.Children.Contains(_draftIcon)) Cards.Children.Add(_draftIcon);
            Canvas.SetLeft(_draftIcon,rect.Left + (_list ? 4 : Math.Max(0,(rect.Width-44)/2)));
            Canvas.SetTop(_draftIcon,rect.Top + (_list ? 6 : Math.Max(0,(rect.Height-75)/2)));
        }
        if (!Cards.Children.Contains(NewName)) Cards.Children.Add(NewName);
        Panel.SetZIndex(NewName,5);
        NewName.Width = Math.Max(40,rect.Width - (_list ? 47 : 0));
        Canvas.SetLeft(NewName,rect.Left + (_list ? 44 : 0));
        Canvas.SetTop(NewName,_list ? rect.Top + 5 : rect.Bottom - 32);
    }
    private TextBlock? _draftIcon;

    internal void EndNaming()
    {
        if (_slot < 0) return;
        _slot = -1;
        _draftIcon = null;
        _renaming = null;
        Empty.Visibility = Visibility.Visible;
        ClearCards();
        LayoutCards();
    }

    private Action? _afterName;

    private void CommitOnOutsideClick(object sender, MouseButtonEventArgs e)
    {
        if (_slot < 0 || _busy || NewName.IsMouseOver) return;
        if (Tree.IsMouseOver || Trail.IsMouseOver || Back.IsMouseOver || Forward.IsMouseOver || Up.IsMouseOver)
            return;
        if (e.OriginalSource == Cards) e.Handled = true;
        FinishThen(() => { if (Keyboard.FocusedElement == null || e.OriginalSource == Cards) Cards.Focus(); });
    }

    private async void FinishThen(Action next)
    {
        if (_busy) return;
        _afterName = next;
        await CommitNameAsync(NewName.Text.Trim());
        var action = _afterName;
        _afterName = null;
        if (_slot < 0) action?.Invoke();
        else { NewName.Focus(); NewName.SelectAll(); }
    }

    private void NameKey(object sender, KeyEventArgs e)
    {
        if (e.Key is not (Key.Enter or Key.Escape)) return;
        e.Handled = true;
        if (_busy) return;
        if (e.Key == Key.Escape) { EndNaming(); Cards.Focus(); return; }
        FinishThen(() => Cards.Focus());
    }

    internal async Task CommitNameAsync(string name)
    {
        if (_busy || _slot < 0) return;
        name = name.Trim();
        var path = _destination;
        var entry = _renaming;
        if (entry != null)
        {
            if (name.Length == 0) { Status.Text = "请输入名称。"; return; }
            if (entry.Label == name) { EndNaming(); return; }
            if (await TransferAsync([entry], entry.Folder ? path : entry.Path, false, name)) EndNaming();
            return;
        }
        _busy = true;
        try
        {
            var project = Virtual(path) ? _project ?? throw new IOException("请先打开项目。") : null;
            string ext = _extension;
            if (name.Length == 0 || name.Equals(ext,StringComparison.OrdinalIgnoreCase)) throw new IOException("请输入名称。");
            if (ext != "" && !name.EndsWith(ext,StringComparison.OrdinalIgnoreCase)) name += ext;
            LibraryRoot.ValidateName(name);
            var store = ResourceManager.Shared.Store;
            var changes = await Task.Run(() =>
            {
                var steps = new List<ResourceStore.Change>();
                var before = project == null ? null : store.ProjectSnapshot(project);
                if (ext.Length == 0)
                {
                    store.CreateFolder(project,Relative(path),name);
                    if (project == null)
                    {
                        var folder = store.InspectFolder(null,Relative(path)+"/"+name);
                        steps.Add(store.ArchiveChange(true,[],folder));
                    }
                }
                else
                {
                    var doc = store.CreateDocument(project,Relative(path),name);
                    steps.Add(store.ArchiveChange(true,[],text:doc with { Folder = null }));
                }
                if (before != null && store.ProjectChange(before,store.ProjectSnapshot(project)) is {} delta) steps.Add(delta);
                return steps.ToArray();
            });
            Record("新建 " + name,changes);
            EndNaming();
            await ReloadAsync("已创建 · " + name);
            int index = Entries.FindIndex(i => i.Label == name && (ext == "" ? i.Folder : i.Text != null));
            if (index >= 0)
            {
                SelectEntry(index,ModifierKeys.None);
                Scroll.ScrollToVerticalOffset(Bounds(index).Top);
            }
        }
        catch (Exception ex) { Status.Text = ex.Message; NewName.Focus(); }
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
        var steps = new List<ResourceStore.Change>();
        string pictures = BrowserPreferences.Current.PictureFolder;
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
            if (!copy && !Virtual(path) && entries.Any(e => e.Folder && !Virtual(e.Path)))
            {
                var docs = manager.Store.ListDocuments(null);
                foreach (var folder in entries.Where(e => e.Folder && !Virtual(e.Path)).Select(e => Relative(e.Path)))
                    RequireClosed(docs.Where(d => d.Directory == folder || d.Directory.StartsWith(folder+"/",StringComparison.OrdinalIgnoreCase)));
            }
            if (!copy && !Virtual(path)) RequireClosed(entries.Where(e => e.Text != null).Select(e => e.Text!));
            if (!Virtual(path) && entries.Any(e => Virtual(e.Path) && e.Text == null))
            {
                var sources = entries.Where(e => Virtual(e.Path) && e.Text == null).Select(e => (Relative(e.Path), e.Image?.Id)).ToArray();
                ForgetHistory();
                batch = await manager.CopyOriginalsAsync(origin!, sources, Relative(path), Ask);
            }
            bool success = batch == null || batch.State != "已取消" && !batch.Items.Any(i => i.Result == "失败");
            if (success)
            {
                await Task.Run(() =>
                {
                    var store = manager.Store;
                    bool local = Virtual(path);
                    var before = local ? store.ProjectSnapshot(origin,project) : null;
                    try
                    {
                        foreach (var entry in entries)
                        {
                            if (batch != null && Virtual(entry.Path) && entry.Text == null) continue;
                            bool duplicate = copy || clipboard == null && Virtual(entry.Path) != local;
                            if (local)
                            {
                                if (entry.Text != null)
                                    store.TransferDocument(entry.Text,Virtual(entry.Path) ? origin : null,project,Relative(path),duplicate,rename);
                                else store.Transfer(Virtual(entry.Path) ? origin : null,project,Relative(entry.Path),
                                    Relative(path),entry.Image,duplicate,rename);
                            }
                            else if (Virtual(entry.Path) && entry.Text != null)
                            {
                                var doc = store.TransferDocument(entry.Text,origin,null,Relative(path),true);
                                steps.Add(store.ArchiveChange(true,[],text:doc));
                            }
                            else steps.Add(TransferGlobal(store,entry,Relative(path),duplicate,rename));
                            completed++;
                        }
                    }
                    finally
                    {
                        if (before != null && store.ProjectChange(before,store.ProjectSnapshot(origin,project)) is {} delta) steps.Add(delta);
                    }
                });
            }
            if (success && !copy && entries.Length == 1 && entries[0].Folder && !Virtual(path))
            {
                var source = entries[0].Path;
                string picture = Picture;
                if (picture == source || picture.StartsWith(source + "/"))
                {
                    var target = path + "/" + (rename ?? entries[0].Label) + picture[source.Length..];
                    BrowserPreferences.Save(BrowserPreferences.Current with { PictureFolder = Relative(target) });
                }
            }
            if (_project == project)
            {
                if (origin == project && entries.Length == 1 && entries[0].Folder && !copy &&
                    (Location == entries[0].Path || Location.StartsWith(entries[0].Path + "/")) &&
                    Virtual(entries[0].Path) == Virtual(path))
                {
                    string parent = path;
                    Location = parent + "/" + (rename ?? entries[0].Label) + Location[entries[0].Path.Length..];
                }
                await ReloadAsync(batch?.Summary ?? $"已完成 {completed} 项");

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
            if (batch == null && _project == project)
                RecordBatch(rename != null ? "重命名" : copy ? "复制" : "移动",steps.ToArray(),pictures);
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
            if (ResourceDrag.Read(e.Data)?.Entry is not { } entry)
            {
                if (!e.Data.GetDataPresent(DataFormats.FileDrop)) return;
                e.Handled=true;
                e.Effects=CanImport(path()) && e.AllowedEffects.HasFlag(DragDropEffects.Copy) ? DragDropEffects.Copy : DragDropEffects.None;
                return;
            }
            string destination = path();
            bool copy = e.KeyStates.HasFlag(DragDropKeyStates.ControlKey) || Virtual(entry.Path) != Virtual(destination);
            e.Effects = !Writable(destination) || _busy ? DragDropEffects.None :
                copy ? DragDropEffects.Copy : DragDropEffects.Move;
            e.Handled = true;
        };
        target.Drop += async (_, e) =>
        {
            if (ResourceDrag.Read(e.Data)?.Entry is not { } entry)
            {
                if (!e.Data.GetDataPresent(DataFormats.FileDrop)) return;
                e.Handled=true;
                e.Effects=CanImport(path()) && e.AllowedEffects.HasFlag(DragDropEffects.Copy) ? DragDropEffects.Copy : DragDropEffects.None;
                if (e.Effects == DragDropEffects.Copy && e.Data.GetData(DataFormats.FileDrop) is string[] files) RunImport(files,path());
                return;
            }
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
