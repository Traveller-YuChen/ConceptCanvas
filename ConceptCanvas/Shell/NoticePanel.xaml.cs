using ConceptCanvas.ResourceManagement;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Threading;

namespace ConceptCanvas.Shell;

public partial class NoticePanel : UserControl
{
    internal sealed class Card(Notice latest, int count)
    {
        public Notice Latest { get; } = latest;
        public int Count { get; } = count;
        public string Heading => Count > 1 ? $"{Latest.Source}  ·  {Count} 条提醒" : Latest.Source;
        public string Action => Count > 1 ? "查看通知" : Latest.ActionLabel;
        internal bool Paused;
        internal long Remaining = 60000;
    }

    private readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromMilliseconds(500) };
    private readonly List<Card> _cards = [];
    private List<Notice> _records = [];
    private int _request;
    private long _lastTick;
    private ResourceManager Manager => ResourceManager.Shared;
    internal bool IsOpen => Center.Visibility == Visibility.Visible;
    internal event Action<int>? CountChanged;
    internal Task Pending { get; private set; } = Task.CompletedTask;

    public NoticePanel()
    {
        InitializeComponent();
        Loaded += (_, _) =>
        {
            Manager.Store.NoticePosted += Posted;
            Pending = RefreshAsync();
        };
        Unloaded += (_, _) =>
        {
            ++_request;
            Manager.Store.NoticePosted -= Posted;
            _timer.Stop();
            _cards.Clear();
            RenderCards();
        };
        _timer.Tick += (_, _) => Tick();
    }

    private void Posted(Notice notice) => Dispatcher.InvokeAsync(() =>
    {
        if (!IsLoaded) return;
        if (notice.Automatic && !IsOpen)
        {
            Tick();
            var previous = _cards.FirstOrDefault(c => c.Latest.Source == notice.Source);
            if (previous != null) _cards.Remove(previous);
            _cards.Insert(0, new Card(notice, (previous?.Count ?? 0) + 1));
            if (_cards.Count > 3) _cards.RemoveAt(3);
            RenderCards();
        }
        Pending = RefreshAsync();
    });

    private void Tick()
    {
        long now = Environment.TickCount64;
        Advance(now - _lastTick);
        _lastTick = now;
    }

    internal void Advance(long elapsed)
    {
        foreach (var card in _cards)
            if (!card.Paused) card.Remaining -= elapsed;
        if (_cards.RemoveAll(c => c.Remaining <= 0) != 0) RenderCards();
    }

    private void RenderCards()
    {
        Cards.ItemsSource = _cards.ToArray();
        Cards.Visibility = _cards.Count == 0 ? Visibility.Collapsed : Visibility.Visible;
        if (_cards.Count == 0) _timer.Stop();
        else _timer.Start();
    }

    private void Pause(object sender, MouseEventArgs e)
    {
        if (((FrameworkElement)sender).DataContext is Card card) card.Paused = true;
    }
    private void Resume(object sender, MouseEventArgs e)
    {
        if (((FrameworkElement)sender).DataContext is Card card) card.Paused = false;
    }
    private void Dismiss(object sender, RoutedEventArgs e)
    {
        _cards.Remove((Card)((FrameworkElement)sender).DataContext);
        RenderCards();
    }

    internal void SetOpen(bool show)
    {
        Center.Visibility = show ? Visibility.Visible : Visibility.Collapsed;
        if (!show) return;
        _cards.Clear();
        RenderCards();
        Status.Text = "";
        Pending = RefreshAsync();
    }

    private void CloseCenter(object sender, RoutedEventArgs e) => SetOpen(false);
    private void Filter(object sender, RoutedEventArgs e) => Display();
    private void Display()
    {
        int unread = _records.Count(n => n.Unread);
        CountChanged?.Invoke(unread);
        Heading.Text = $"通知  ·  {unread} 条未读";
        bool filter = UnreadOnly.IsChecked == true;
        Records.ItemsSource = filter ? _records.Where(n => n.Unread).ToArray() : _records;
        ReadAll.IsEnabled = unread != 0;
        Clear.IsEnabled = _records.Count != 0;
        Empty.Text = filter ? "没有未读通知" : "暂无通知";
        Empty.Visibility = Records.Items.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    private async Task RefreshAsync()
    {
        int request = ++_request;
        try
        {
            var rows = await Task.Run(Manager.Store.Notices);
            if (request != _request) return;
            _records = rows;
            Display();
        }
        catch (Exception ex) { if (request == _request) Status.Text = ex.Message; }
    }

    private void MarkAll(object sender, RoutedEventArgs e) => Pending = UpdateAsync(null, false);
    private void ClearAll(object sender, RoutedEventArgs e)
    {
        if (MessageBox.Show(Window.GetWindow(this), "清空全部通知？导入历史、任务记录和文件均会保留。",
            "清空通知", MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.No) == MessageBoxResult.Yes)
            Pending = UpdateAsync(null, true);
    }
    private void MarkOne(object sender, RoutedEventArgs e) =>
        Pending = UpdateAsync(((Notice)((FrameworkElement)sender).DataContext).Id, false);
    private void DeleteOne(object sender, RoutedEventArgs e) =>
        Pending = UpdateAsync(((Notice)((FrameworkElement)sender).DataContext).Id, true);

    private async Task UpdateAsync(string? id, bool delete)
    {
        try
        {
            await Task.Run(() => Manager.Store.UpdateNotices(id, delete));
            await RefreshAsync();
        }
        catch (Exception ex) { Status.Text = ex.Message; }
    }

    private void OpenCard(object sender, RoutedEventArgs e)
    {
        var card = (Card)((FrameworkElement)sender).DataContext;
        UnreadOnly.IsChecked = false;
        SetOpen(true);
        if (card.Count == 1) Pending = OpenAsync(card.Latest);
    }

    private void OpenRecord(object sender, RoutedEventArgs e) =>
        Pending = OpenAsync((Notice)((FrameworkElement)sender).DataContext);

    internal async Task OpenAsync(Notice notice)
    {
        Status.Text = "";
        try
        {
            await UpdateAsync(notice.Id, false);
            if (!IsLoaded || !IsOpen) return;
            Window? dialog = null;
            if (notice.Target is "batch" or "duplicates" or "errors")
            {
                var header = await Task.Run(() => Manager.Store.NoticeBatch(notice.Key));
                if (header != null)
                    dialog = new ImportHistoryWindow(Manager.Store, [header], notice.Target == "duplicates", notice.Target == "errors");
            }
            else if (notice.Target == "recycle")
            {
                if (await Task.Run(() => Manager.Store.WarnedLeaves(notice.Key).Count > 0))
                    dialog = new RecycleWindow(Manager, notice.Key);
            }
            else if (Enum.TryParse<Job>(notice.Key, out var job) && Enum.IsDefined(job) &&
                await Task.Run(() => Manager.Store.JobHistory(job, notice.Stamp).Count != 0))
                dialog = new MaintenanceWindow(Manager, job, notice.Stamp);
            if (dialog == null) { Status.Text = "对应记录已失效，未打开其他记录。"; return; }
            if (!IsLoaded || !IsOpen) return;
            dialog.Owner = Window.GetWindow(this);
            dialog.ShowDialog();
        }
        catch (Exception ex) { Status.Text = "无法查看 · " + ex.Message; }
    }
}
