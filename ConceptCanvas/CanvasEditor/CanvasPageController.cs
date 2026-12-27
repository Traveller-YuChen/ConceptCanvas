using ConceptCanvas.Workspace;
using ConceptCanvas.ResourceManagement;
namespace ConceptCanvas.CanvasEditor;

public sealed class CanvasPageController : PageControllerBase
{
    public CanvasPageController(Guid pageId, PageState state, object view)
        : base(pageId, state, view, "CanvasPage") { }

    internal bool Closed { get; private set; }
    internal string? IndexWarning { get; private set; }

    protected override Task OnDisposeAsync()
    {
        Closed = true;
        return Task.CompletedTask;
    }

    private void UpdateIndex(bool opening)
    {
        try
        {
            CanvasId = ResourceManager.Shared.Store.Index(CanvasId, FilePath, Elements, opening);
            IndexWarning = null;
        }
        catch (Exception ex)
        {
            // The canvas is authoritative. A failed index can be rebuilt when reopening it.
            IndexWarning = "资源索引更新失败 · " + ex.Message;
        }
    }

    public Guid CanvasId { get; private set; } = Guid.NewGuid();
    private readonly List<CanvasElement> _elements = new();
    public IReadOnlyList<CanvasElement> Elements => _elements;
    public IEnumerable<CanvasBlockItem> Nodes => _elements.OfType<CanvasBlockItem>();

    private readonly List<CanvasEdge> _edges = new();
    public IReadOnlyList<CanvasEdge> Edges => _edges;

    public CanvasEdge Connect(CanvasElement from, CanvasElement to, string label)
    {
        if (string.IsNullOrWhiteSpace(label)) throw new ArgumentException("请填写关系名称。");
        if (from == to || !_elements.Contains(from) || !_elements.Contains(to))
            throw new ArgumentException("请选择当前画布上的两个不同元素。");
        var edge = new CanvasEdge(from, to, label);
        _edges.Add(edge);
        MarkChanged();
        return edge;
    }

    public string FilePath => State.Path;
    public string SaveStatus => !State.IsSaved ? "未保存" : FilePath.Length == 0 ? "新画布" : "已保存";
    public (double X, double Y, double Zoom) CameraState { get; set; } = (0, 0, 1);

    protected override async Task OnInitializeAsync()
    {
        if (string.IsNullOrEmpty(FilePath)) return;
        var data = await Task.Run(() => CanvasFile.Read(FilePath));
        CanvasId = data.CanvasId;
        _elements.AddRange(data.Elements);
        _edges.AddRange(data.Edges);
        CameraState = (data.X, data.Y, data.Zoom);
        await Task.Run(() => UpdateIndex(true));
    }

    internal void Relocate(string path)
    {
        State.Path = path;
        NotifyPropertyChanged(nameof(FilePath));
    }

    public void SaveTo(string path)
    {
        var (x, y, zoom) = CameraState;
        Guid id = FilePath.Length > 0 && !string.Equals(FilePath, path, StringComparison.OrdinalIgnoreCase)
            ? Guid.NewGuid() : CanvasId;
        CanvasFile.Write(path, Elements, Edges, x, y, zoom, canvasId: id);
        CanvasId = id;
        State.Path = path;
        UpdateIndex(false);
        State.IsSaved = true;
        NotifyPropertyChanged(nameof(FilePath));
        NotifyPropertyChanged(nameof(SaveStatus));
    }

    public CanvasBlockItem Add(double x, double y)
    {
        var node = new CanvasBlockItem { X = x, Y = y };
        AddElement(node);
        return node;
    }

    internal void AddElement(CanvasElement element)
    {
        element.Validate();
        if (_elements.Any(e => e.Key == element.Key))
            throw new ArgumentException("当前画布中已有同类型同标识的元素。");
        _elements.Add(element);
        MarkChanged();
    }

    public void RemoveSelection(HashSet<CanvasElement> elements, HashSet<CanvasEdge> edges)
    {
        _edges.RemoveAll(edge => edges.Contains(edge) || elements.Contains(edge.From) || elements.Contains(edge.To));
        _elements.RemoveAll(elements.Contains);
        MarkChanged();
    }

    public void MarkChanged()
    {
        State.LastModifiedTime = DateTime.Now;
        bool saved = _elements.Count == 0 && FilePath.Length == 0;
        if (saved == State.IsSaved) return;
        State.IsSaved = saved;
        NotifyPropertyChanged(nameof(SaveStatus));
    }
}
