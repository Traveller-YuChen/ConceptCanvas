using System.IO;
using System.Windows;
using System.Windows.Controls;
using static ConceptCanvas.ResourceManagement.ResourceStore;

namespace ConceptCanvas.ResourceManagement;

internal sealed class ImportLogPane : DockPanel
{
    private readonly ResourceManager _manager;
    private readonly Action<ImportPlan,ImportItem[]> _retry;
    private readonly Action<string> _navigate;
    private readonly ListView _rows = new() { SelectionMode=SelectionMode.Extended };
    private readonly WrapPanel _tools = new();
    private readonly TextBlock _title = new() { Margin=new Thickness(5,8,5,10),TextWrapping=TextWrapping.Wrap };
    private List<BatchHeader> _batches = [];
    private List<ImportItem> _items = [];
    private BatchHeader? _batch;
    private string _query="", _state="";
    private int _request;

    internal ImportLogPane(ResourceManager manager,Action<ImportPlan,ImportItem[]> retry,Action<string> navigate)
    {
        _manager=manager; _retry=retry; _navigate=navigate;
        Margin=new Thickness(12,0,6,0);
        SetDock(_tools,Dock.Top);
        SetDock(_title,Dock.Top);
        Children.Add(_tools); Children.Add(_title); Children.Add(_rows);
        _rows.SetResourceReference(Control.ForegroundProperty,"Brush.TextPrimary");
        _rows.Background=System.Windows.Media.Brushes.Transparent;
        _rows.BorderThickness=new Thickness(0);
        _rows.MouseDoubleClick += async (_,_) =>
        {
            if (_rows.SelectedItem is BatchHeader header) await LoadAsync(header);
            else Locate(false);
        };
        _rows.KeyDown += async (_,e) =>
        {
            if (e.Key==System.Windows.Input.Key.Enter && _rows.SelectedItem is BatchHeader header)
            { e.Handled=true; await LoadAsync(header); }
        };
        Loaded += async (_,_) => await ReloadAsync();
    }

    private void Tool(string title,Action run)
    {
        var button = new Button { Content=title,Margin=new Thickness(2) };
        button.SetResourceReference(StyleProperty,"PanelAction");
        button.Click += (_,_) => run();
        _tools.Children.Add(button);
    }

    private void Columns(params (string Label,string Name,double Width)[] fields)
    {
        var view = new GridView();
        foreach (var field in fields)
            view.Columns.Add(new GridViewColumn { Header=field.Label,Width=field.Width,
                DisplayMemberBinding=new System.Windows.Data.Binding(field.Name) });
        _rows.View=view;
    }

    internal Task ReloadAsync() => LoadAsync(null);

    private async Task LoadAsync(BatchHeader? batch)
    {
        int request=++_request;
        _title.Text="正在读取导入历史…";
        _tools.Children.Clear();
        _rows.ItemsSource=null;
        try
        {
            if (batch == null)
            {
                var data=await Task.Run(() => _manager.Store.History());
                if (request!=_request) return;
                _batches=data;
                _batch=null;
                Columns(("时间、状态与统计","Summary",600),("来源与目标","Target",440));
                Tool("查看批次",async () => { if (_rows.SelectedItem is BatchHeader selected) await LoadAsync(selected); });
                Tool("刷新",async () => await ReloadAsync());
            }
            else
            {
                var data=await Task.Run(() => _manager.Store.ReadItems(batch.Id));
                if (request!=_request) return;
                _items=data;
                _batch=batch;
                _query="";
                Columns(("结果","Result",82),("来源","Source",330),("实际位置或原因","Detail",390),("相对目录","Folder",200));
                Tool("返回批次",async () => await ReloadAsync());
                Tool("定位来源",() => Locate(true));
                Tool("定位目标",() => Locate(false));
                if (_items.FirstOrDefault()?.Retry is {} plan)
                {
                    void Retry(IEnumerable<ImportItem> list)
                    {
                        var items=list.Where(i => i.Result is "失败" or "未执行")
                            .Select(i => i with {Result="未执行",Detail="",RetryData=null}).ToArray();
                        if (items.Length==0) { _title.Text="没有符合条件的项目。"; return; }
                        _retry(plan with {Paths=items.Select(i=>i.Source).ToArray()},items);
                    }
                    Tool("重试失败项",() => Retry(_items.Where(i => i.Result=="失败")));
                    Tool("重试所选",() => Retry(_rows.SelectedItems.Cast<ImportItem>().Where(i => i.Result=="失败")));
                    Tool("继续未执行项",() => Retry(_items.Where(i => i.Result=="未执行")));
                }
                var combo=new ComboBox { ItemsSource=_items.Select(i=>i.Result).Distinct().Prepend("全部结果").ToArray(), SelectedIndex=0,MinWidth=110 };
                combo.SetResourceReference(StyleProperty,"PanelCombo");
                combo.SelectionChanged += (_,_) => { _state=combo.SelectedIndex>0 ? (string)combo.SelectedItem : ""; Filter(_query); };
                _tools.Children.Add(combo);
            }
            _state="";
            Filter(_query);
        }
        catch (Exception ex) { _title.Text=ex.Message; Tool("返回批次",async () => await ReloadAsync()); }
    }

    internal void Filter(string query)
    {
        _query=query.Trim();
        if (_batch == null)
        {
            _rows.ItemsSource=_batches.Where(b=>ResourceQuery.Matches(b.Summary+" "+b.Target,_query)).ToArray();
            _title.Text=$"导入历史　{_rows.Items.Count} 个批次";
        }
        else
        {
            _rows.ItemsSource=_items.Where(i=>(_state=="" || i.Result==_state) &&
                ResourceQuery.Matches(i.Source+" "+i.Detail+" "+i.Result,_query)).ToArray();
            _title.Text=$"{_batch.Summary}\n{_batch.Target}　当前显示 {_rows.Items.Count} 项";
        }
    }

    private async void Locate(bool source)
    {
        if (_rows.SelectedItem is not ImportItem item) return;
        try
        {
            if (source)
            {
                if (!Path.IsPathFullyQualified(item.Source) || !Path.Exists(item.Source)) throw new IOException("来源已移动或不存在。");
                System.Diagnostics.Process.Start(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows),"explorer.exe"),
                    $"/select,\"{item.Source}\"")?.Dispose();
                return;
            }
            string? folder=await Task.Run(() =>
            {
                if (item.EmptyFolder && item.Result=="导入") return item.Detail;
                if (!Guid.TryParse(item.Resource,out var id)) return null;
                var store=_manager.Store;
                return store.ListDocuments(null).FirstOrDefault(d=>d.Id==item.Resource)?.Directory ??
                    Path.GetDirectoryName(store.ListImages().FirstOrDefault(i=>i.Id==id)?.RelativePath);
            });
            if (folder==null) throw new IOException("没有可定位的目标。");
            if (IsLoaded) _navigate(ResourcePaths.FromStorage(folder));
        }
        catch (Exception ex) { _title.Text=ex.Message; }
    }
}
