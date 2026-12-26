using ConceptCanvas.Workspace;
namespace ConceptCanvas.CanvasEditor;

public sealed class CanvasPageController : PageControllerBase
{
    public CanvasPageController(Guid pageId, PageState state, object view)
        : base(pageId, state, view, "CanvasPage") { }

    private readonly List<CanvasBlockItem> _nodes = new();
    public IReadOnlyList<CanvasBlockItem> Nodes => _nodes;

    private readonly List<CanvasEdge> _edges = new();
    public IReadOnlyList<CanvasEdge> Edges => _edges;

    public CanvasEdge Connect(CanvasBlockItem from, CanvasBlockItem to, string label)
    {
        if (from == to || !_nodes.Contains(from) || !_nodes.Contains(to))
            throw new ArgumentException("请选择当前画布上的两个不同节点。");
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
        _nodes.AddRange(data.Nodes);
        _edges.AddRange(data.Edges);
        CameraState = (data.X, data.Y, data.Zoom);
    }

    internal void Relocate(string path)
    {
        State.Path = path;
        NotifyPropertyChanged(nameof(FilePath));
    }

    public void SaveTo(string path)
    {
        var (x, y, zoom) = CameraState;
        CanvasFile.Write(path, Nodes, Edges, x, y, zoom);
        State.Path = path;
        State.IsSaved = true;
        NotifyPropertyChanged(nameof(FilePath));
        NotifyPropertyChanged(nameof(SaveStatus));
    }

    public CanvasBlockItem Add(double x, double y)
    {
        var node = new CanvasBlockItem { X = x, Y = y };
        _nodes.Add(node);
        MarkChanged();
        return node;
    }

    public void RemoveSelection(HashSet<CanvasBlockItem> nodes, HashSet<CanvasEdge> edges)
    {
        _edges.RemoveAll(edge => edges.Contains(edge) || nodes.Contains(edge.From) || nodes.Contains(edge.To));
        _nodes.RemoveAll(nodes.Contains);
        MarkChanged();
    }

    public void MarkChanged()
    {
        State.LastModifiedTime = DateTime.Now;
        bool saved = _nodes.Count == 0 && FilePath.Length == 0;
        if (saved == State.IsSaved) return;
        State.IsSaved = saved;
        NotifyPropertyChanged(nameof(SaveStatus));
    }
}
