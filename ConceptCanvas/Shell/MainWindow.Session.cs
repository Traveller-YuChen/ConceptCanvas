using ConceptCanvas.Tabs;
using ConceptCanvas.TextEditor;
using ConceptCanvas.Workspace;
using System.IO;
using System.Text.Json;
using System.Windows;
using System.Windows.Input;

namespace ConceptCanvas.Shell;

public partial class MainWindow
{
    // A null path represents the unique home tab. Never serialize document bodies.
    private sealed record SessionTab(string? Path, bool Pinned);
    private sealed record Session(int Version, string? Folder, bool ShowFolder, SessionTab[] Tabs, int Active)
    {
        public bool Maximized { get; init; } = true;
        public double LeftWidth { get; init; } = DefaultLeft;
        public double RightWidth { get; init; } = DefaultRight;
    }
    // A portable build can be launched from a shortcut with a different working directory.
    internal static string SessionPath { get; } = Path.Combine(
        WorkplaceLayout.Installed || File.Exists(Path.Combine(WorkplaceLayout.ProjectRoot, "ConceptCanvas.csproj"))
            ? WorkplaceLayout.ProjectRoot : AppContext.BaseDirectory, ".runtime-data", "session.json");
    internal Task SessionReady { get; private set; } = Task.CompletedTask;

    private void SaveSession()
    {
        var tabs = new List<SessionTab>();
        int active = -1;
        foreach (var tab in _viewModel.Navigation.OpenPages)
        {
            string? path = null;
            if (tab.Definition.Type != PageType.startPage)
            {
                if (tab.Definition.Type is not (PageType.text or PageType.canvas) ||
                    !_viewModel.PageManager.TryGetState(tab.PageId, out var state) ||
                    state?.Path is not { Length: > 0 } target) continue;
                if (tab.Definition.Type == PageType.text &&
                    (!_viewModel.PageManager.TryGetController(tab.PageId, out var page) ||
                     page is not TextPageController { HasBackingFile: true })) continue;
                path = target;
            }
            if (tab == _viewModel.TabManager.SelectedItem) active = tabs.Count;
            tabs.Add(new(path, tab.IsPinned));
        }
        var session = new Session(1, _folder, FolderPanel.Visibility == Visibility.Visible, tabs.ToArray(), active)
        { LeftWidth = _leftWidth, RightWidth = _rightWidth, Maximized = _lastMaximized };
        string temp = SessionPath + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(SessionPath)!);
            File.WriteAllBytes(temp, JsonSerializer.SerializeToUtf8Bytes(session));
            File.Move(temp, SessionPath, overwrite: true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            try { File.Delete(temp); } catch (IOException) { } catch (UnauthorizedAccessException) { }
            MessageBox.Show(this, "本次无法记录打开的标签，不影响已经保存的文档。\n" + ex.Message,
                "会话恢复", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

    private void DismissSessionNotice(object sender, RoutedEventArgs e) => SessionNotice.Visibility = Visibility.Collapsed;

    private void ReportSession(string message, string? detail = null)
    {
        SessionMessage.Text = message;
        SessionMessage.ToolTip = detail;
        SessionNotice.Visibility = Visibility.Visible;
    }

    private async Task RestoreSessionAsync()
    {
        if (!File.Exists(SessionPath) || Keyboard.Modifiers.HasFlag(ModifierKeys.Shift))
        {
            WindowState = WindowState.Maximized;
            if (WorkplaceLayout.Installed && !File.Exists(SessionPath) && !Keyboard.Modifiers.HasFlag(ModifierKeys.Shift))
            {
                try
                {
                    const string sample = "雾港来信.ccanvas";
                    string folder = Path.Combine(WorkplaceLayout.ProjectRoot, "Examples");
                    string path = Path.Combine(folder, sample);
                    Directory.CreateDirectory(folder);
                    if (!File.Exists(path)) File.Copy(Path.Combine(AppContext.BaseDirectory, "Samples", sample), path);
                    await _viewModel.OpenLocalFileAsync(path);
                    ReportSession("欢迎来到雾港。单击“沈岚”查看设定，按 F1 学习操作。可用“画布另存为”保存自己的版本。");
                    return;
                }
                catch (Exception ex) when (IsUnavailable(ex))
                {
                    ReportSession("示例未能打开，可按 Ctrl+N 新建画布。", ex.Message);
                }
            }
            await _viewModel.EnsureStartPageAsync();
            return;
        }

        Session? session;
        try
        {
            session = JsonSerializer.Deserialize<Session>(File.ReadAllBytes(SessionPath));
            if (session is not { Version: 1, Tabs: not null } || session.Tabs.Any(t => t == null))
                throw new JsonException();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            await _viewModel.EnsureStartPageAsync();
            ReportSession("无法读取上次会话，已打开主页。", SessionPath);
            return;
        }

        if (session.Maximized) WindowState = WindowState.Maximized;
        if (session.LeftWidth >= 126) _leftWidth = session.LeftWidth;
        if (session.RightWidth >= 196) _rightWidth = session.RightWidth;
        var skipped = new List<string>();
        TabItemModel? active = null;
        IsEnabled = false;
        try
        {
            ReportSession("正在恢复上次打开的资料…");
            if (session.Folder is string root)
            {
                try
                {
                    if (!Path.IsPathFullyQualified(root)) throw new InvalidDataException();
                    await ReadFolderAsync(root, restoring: true);
                    if (!session.ShowFolder) ShowProject(false);
                }
                catch (Exception ex) when (IsUnavailable(ex)) { skipped.Add(root); }
            }

            for (int i = 0; i < session.Tabs.Length && IsLoaded; i++)
            {
                var item = session.Tabs[i];
                try
                {
                    if (item.Path is string path)
                    {
                        if (!Path.IsPathFullyQualified(path)) throw new InvalidDataException();
                        await _viewModel.OpenLocalFileAsync(path);
                    }
                    else await _viewModel.OpenPageAsync(PageDefinition.StartPage, "主页");
                    var tab = _viewModel.TabManager.SelectedItem!;
                    if (item.Pinned) _viewModel.TabManager.PinTab(tab);
                    if (i == session.Active) active = tab;
                }
                catch (Exception ex) when (IsUnavailable(ex)) { skipped.Add(item.Path ?? "主页"); }
            }
            if (!IsLoaded) return;
            if (active != null) await _viewModel.Navigation.SelectTabAsync(active);
            else if (!_viewModel.TabManager.HasTabs && session.Tabs.Length != 0)
                await _viewModel.EnsureStartPageAsync();
            HighlightFile();
            if (skipped.Count > 0)
                ReportSession($"上次会话有 {skipped.Count} 项无法打开，已跳过。", string.Join("\n", skipped.Take(10)));
        }
        finally
        {
            IsEnabled = true;
            if (skipped.Count == 0) SessionNotice.Visibility = Visibility.Collapsed;
        }
    }

    private static bool IsUnavailable(Exception error) => error is IOException or UnauthorizedAccessException
        or InvalidDataException or JsonException or ArgumentException or NotSupportedException;
}
