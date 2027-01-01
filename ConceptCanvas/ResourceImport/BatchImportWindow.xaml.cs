using System.Windows;
using System.Windows.Controls;
using Microsoft.Win32;
using System.IO;

namespace ConceptCanvas.ResourceManagement;

public partial class BatchImportWindow : Window
{
    private readonly ImportPlan _plan;
    private readonly ManualResetEventSlim _pause = new(true);
    private bool _advanced;
    private bool _closed;
    private ImportItem[]? _retry;
    internal event Action<ImportBatch>? Finished;
    private FolderChoice? _folderRule;
    private readonly CancellationTokenSource _stop = new();
    private bool _running;
    private readonly bool _scan;
    internal ImportBatch? Batch { get; private set; }
    internal string Storage => ((DestinationChoice)Directories.SelectedItem).Path;
    private record DestinationChoice(string Path, string Name)
    {
        public override string ToString() => Name;
    }

    internal BatchImportWindow(ImportPlan plan, string[] folders, bool scan = false)
    {
        InitializeComponent();
        _plan = plan;
        _scan = scan;
        Heading.Text = $"已选择 {plan.Paths.Length} 项";
        bool project = plan.Project != null;
        Destination.Text = project ? $"项目引用位置  /{plan.Folder}    ·    全局存储位置" : "全局存储位置";
        if (project) Directories.Items.Add(new DestinationChoice("", "待整理（自动创建批次）"));
        foreach (var path in folders.Prepend("images").Distinct().Where(p => !LibraryRoot.Reserved(p)))
        {
            int index = Directories.Items.Add(new DestinationChoice(path,ResourcePaths.FromStorage(path)));
            if (!project && path == plan.Folder) Directories.SelectedIndex = index;
        }
        if (project)
        {
            Directories.SelectedIndex = 0;
            if (plan.Settings.RouteProjectPictures)
                foreach (DestinationChoice option in Directories.Items)
                    if (option.Path == plan.Settings.PictureFolder) Directories.SelectedItem = option;
        }
        Start.IsEnabled = Directories.SelectedIndex >= 0;
        Progress.Text = "默认保留目录结构。跳过链接和联接点，规则仅作用于本次导入。";
        if (scan)
        {
            Title = Heading.Text = "手动扫描重复图片";
            Destination.Text = (plan.Project ?? "全局库") + " / " + plan.Folder;
            Directories.Visibility = Flatten.Visibility = Visibility.Collapsed;
            Progress.Text = "核对已登记的图片及下级目录，按完整内容校验值分组。不会删除或合并文件。";
            Start.Content = "开始扫描";
            Start.IsEnabled = true;
        }
        Closing += (_, e) => { if (_running) { e.Cancel = true; RequestCancel(); } };
        Closed += (_, _) => { _closed = true; if (_running) RequestCancel(); else DisposeTokens(); };
    }

    private void DisposeTokens() { _pause.Dispose(); _stop.Dispose(); }

    internal void StartNow(ImportItem[]? retry)
    {
        _retry = retry;
        Directories.Visibility = Flatten.Visibility = Destination.Visibility = Visibility.Collapsed;
        Begin(this,new RoutedEventArgs());
        ShowIfSlow();
    }

    private async void ShowIfSlow()
    {
        await Task.Delay(450);
        if (_running && !_closed && !IsVisible) Show();
    }

    internal void ConfigureAdvanced(string[] references)
    {
        Title = Heading.Text = "高级导入";
        _advanced = true;
        Options.Visibility = Sources.Visibility = Visibility.Visible;
        if (_plan.Project == null) References.Visibility = ReferenceLabel.Visibility = Visibility.Collapsed;
        else
        {
            Destination.Text = "全局存储位置";
            foreach (string folder in references.Prepend("").Distinct())
            {
                References.Items.Add(new DestinationChoice(folder,folder.Length == 0 ? "项目资源库" : "项目资源库/" + folder));
                if (folder == _plan.Folder) References.SelectedIndex = References.Items.Count-1;
            }
        }
        foreach (var kind in BrowserPreferences.Groups(_plan.Settings.Types).Keys.Append("其他"))
            Kinds.Children.Add(new CheckBox { Content=kind, Style=(Style)FindResource("PanelCheck"),
                Foreground=Foreground,Margin=new Thickness(0,2,14,2) });
        void Choices(ComboBox box,params string[] choices) { box.ItemsSource=choices; box.SelectedIndex=0; }
        Choices(Folders,"跟随设置","合并","自动重命名","跳过","询问");
        Choices(Names,"询问","自动重命名","跳过","替换（不可替换时询问）");
        if (_plan.Project == null) Choices(Copies,"跟随设置","询问","保留副本","跳过");
        else Choices(Copies,"跟随设置","询问","保留副本","跳过","复用已有原件");
        Start.IsEnabled=false;
    }

    private void AppendPaths(string[] paths)
    {
        foreach (string path in paths) if (!Paths.Items.Contains(path)) Paths.Items.Add(path);
        Start.IsEnabled = Paths.Items.Count > 0 && Directories.SelectedIndex >= 0;
    }

    private void AddFiles(object sender,RoutedEventArgs e)
    {
        var picker = new OpenFileDialog { DereferenceLinks=false, Multiselect=true };
        if (picker.ShowDialog(this)==true) AppendPaths(picker.FileNames);
    }
    private void AddDirectories(object sender,RoutedEventArgs e)
    {
        var picker = new OpenFolderDialog { Multiselect=true };
        if (picker.ShowDialog(this)==true) AppendPaths(picker.FolderNames);
    }
    private void RemovePaths(object sender,RoutedEventArgs e)
    {
        foreach (var path in Paths.SelectedItems.Cast<string>().ToArray()) Paths.Items.Remove(path);
        AppendPaths([]);
    }

    private ImportPlan AdvancedPlan()
    {
        var settings = _plan.Settings;
        if (Folders.SelectedIndex > 0) settings = settings with { PromptFolderConflict=Folders.SelectedIndex==4,
            SilentFolderChoice=(FolderChoice)Math.Min(2,Folders.SelectedIndex-1) };
        if (Copies.SelectedIndex > 0) settings = settings with { DuplicateMode=1 };
        return _plan with {
            Settings=settings,Paths=Paths.Items.Cast<string>().ToArray(),TopOnly=TopOnly.IsChecked==true,
            Types=Kinds.Children.OfType<CheckBox>().Where(c => c.IsChecked==true).Select(c => (string)c.Content).ToArray(),
            Flatten=Flatten.IsChecked==true, Automatic=false,
            Folder=_plan.Project == null ? Storage : ((DestinationChoice)References.SelectedItem).Path,
            Storage=_plan.Project == null || Storage == "" ? null : Storage,
            OnName=Names.SelectedIndex switch { 1=>ImportChoice.Rename,2=>ImportChoice.Skip,3=>ImportChoice.Replace,_=>null },
            OnDuplicate=Copies.SelectedIndex switch { 2=>ImportChoice.Keep,3=>ImportChoice.Skip,
                4=>_plan.Project == null ? ImportChoice.Keep : ImportChoice.Reuse,_=>null }
        };
    }

    private void TogglePause(object sender,RoutedEventArgs e)
    {
        if (_pause.IsSet) { _pause.Reset(); PauseTask.Content="继续"; }
        else { _pause.Set(); PauseTask.Content="暂停"; }
    }

    private void RequestCancel()
    {
        _stop.Cancel();
        _pause.Set();
        PauseTask.IsEnabled = false;
        Stop.IsEnabled = false;
        Progress.Text = "正在取消，已完成项目将保留。";
    }

    private void Cancel(object sender, RoutedEventArgs e)
    {
        if (_running) RequestCancel(); else Close();
    }

    private async void Begin(object sender, RoutedEventArgs e)
    {
        if (Batch != null || (string)Start.Content == "关闭") { Close(); return; }
        _running = true;
        Start.IsEnabled = Directories.IsEnabled = Flatten.IsEnabled = false;
        Bar.Visibility = Visibility.Visible;
        Sources.Visibility = Options.Visibility = Visibility.Collapsed;
        Start.Visibility = Visibility.Collapsed;
        if (!_scan) PauseTask.Visibility = Visibility.Visible;
        Progress.Text = _scan ? "正在检查图片…" : "正在扫描来源…";
        try
        {
            var plan = _advanced ? AdvancedPlan() : _plan;
            Heading.Text = _scan ? "扫描重复图片" : $"正在导入 · {plan.Paths.Length} 个来源";
            Window DialogOwner()
            {
                if (!IsVisible && !_closed) Show();
                return this;
            }
            void Report(string text) => Dispatcher.InvokeAsync(() =>
            {
                if (_running && !_stop.IsCancellationRequested) Progress.Text = text;
            });
            Batch = _scan ? await ResourceManager.Shared.ScanAsync(_plan.Project, _plan.Folder, _stop.Token, Report) :
                await ResourceManager.Shared.ImportBatchAsync(plan, conflict => Dispatcher.Invoke(() =>
            {
                if (_stop.IsCancellationRequested) return new Decision(ImportChoice.Cancel);
                var dialog = new ImportConflictWindow(conflict) { Owner = DialogOwner() };
                dialog.ShowDialog();
                return dialog.Result;
            }), _stop.Token, Report, folderPrompt: path => Dispatcher.Invoke(() =>
            {
                if (_folderRule != null || _stop.IsCancellationRequested) return _folderRule;
                var dialog = new FolderConflictWindow(path) { Owner = DialogOwner() };
                if (dialog.ShowDialog() != true) return (FolderChoice?)null;
                if (dialog.Repeat.IsChecked == true) _folderRule = dialog.Choice;
                return dialog.Choice;
            }),pause:_pause,count:(i,total,bytes) => Dispatcher.InvokeAsync(() =>
            {
                if (!_running) return;
                Heading.Text=$"导入资源　{i:N0} / {total:N0} 项　{bytes/1048576d:N2} MiB";
                Bar.IsIndeterminate=false;
                Bar.Maximum=total;
                Bar.Value=i;
            }),retryItems:_retry);
            if (_closed) return;
            Finished?.Invoke(Batch);
            var failures = Batch.Items.Where(i => i.Result=="失败").ToArray();
            if (!_scan && failures.Length==0) { _running=false; Close(); return; }
            Heading.Text = Batch.State;
            Progress.Text = Batch.Summary + "\n" + string.Join("\n",failures.Take(5).Select(i => Path.GetFileName(i.Source)+" · "+i.Detail))
                + "\n逐项结果及重试见「导入 → 导入历史」。";
            if (!IsVisible) Show();
        }
        catch (Exception ex)
        {
            if (!_closed) { Heading.Text="任务未完成"; Progress.Text=ex.Message; if (!IsVisible) Show(); }
        }
        finally
        {
            if (_closed && _running) DisposeTokens();
            _running = false;
            Start.Content = "关闭";
            Start.Visibility = Visibility.Visible;
            Stop.Visibility = PauseTask.Visibility = Visibility.Collapsed;
            Bar.Visibility = Visibility.Collapsed;
            Start.IsEnabled = Stop.IsEnabled = true;
        }
    }
}
