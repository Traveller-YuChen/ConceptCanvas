using System.IO;
using ConceptCanvas.Workspace;
using ConceptCanvas.ResourceManagement;
namespace ConceptCanvas.CanvasEditor;

public sealed partial class CanvasPageController : PageControllerBase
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

    private DocumentVersion _diskVersion = new(null);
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
        Record(() => _edges.Remove(edge), () => _edges.Add(edge), "创建关系 · " + label, [from, to]);
        return edge;
    }

    public string FilePath => State.Path;
    public string SaveStatus => !State.IsSaved ? "未保存" : FilePath.Length == 0 ? "新画布" : "已保存";
    public (double X, double Y, double Zoom) CameraState { get; set; } = (0, 0, 1);

    protected override async Task OnInitializeAsync()
    {
        if (string.IsNullOrEmpty(FilePath)) return;
        var (data, version) = await Task.Run(() => CanvasFile.ReadVersioned(FilePath));
        _diskVersion = version;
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

    private bool IsCurrent(string path) => FilePath.Length > 0 &&
        string.Equals(Path.GetFullPath(FilePath), Path.GetFullPath(path), StringComparison.OrdinalIgnoreCase);

    public void SaveTo(string path) =>
        Save(path, IsCurrent(path) ? _diskVersion : new DocumentVersion(null));

    internal void SaveConfirmed(string path, DocumentConflictException conflict)
    {
        if (!string.Equals(Path.GetFullPath(path), conflict.Target, StringComparison.OrdinalIgnoreCase))
            throw new IOException("保存目标已变化，请重新选择。");
        Save(path, conflict.Current);
    }

    internal string? SaveCopy(string path)
    {
        if (IsCurrent(path) || !path.EndsWith(CanvasFile.Extension, StringComparison.OrdinalIgnoreCase))
            throw new IOException("请为副本选择新的 .ccanvas 文件名。");
        if (View is CanvasPageView canvas) canvas.PrepareSave();
        var (x, y, zoom) = CameraState;
        var id = Guid.NewGuid();
        CanvasFile.Write(path, Elements, Edges, x, y, zoom, overwrite: false, canvasId: id);
        try
        {
            ResourceManager.Shared.Store.Index(id, path, Elements, false);
            return null;
        }
        catch (Exception ex)
        {
            return "副本资源索引更新失败，重新打开副本时将重试。" + ex.Message;
        }
    }

    private void Save(string path, DocumentVersion expected)
    {
        if (View is CanvasPageView canvas) canvas.PrepareSave();
        var (x, y, zoom) = CameraState;
        Guid id = FilePath.Length > 0 && !IsCurrent(path) ? Guid.NewGuid() : CanvasId;
        _diskVersion = CanvasFile.Write(path, Elements, Edges, x, y, zoom, canvasId: id, expected: expected);
        CanvasId = id;
        State.Path = path;
        UpdateIndex(false);
        StartSavedHistory();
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
        Record(() => _elements.Remove(element), () => _elements.Add(element), element is CanvasBlockItem ? "添加概念" : "添加" + element.Caption, [element]);
    }

    internal void AddImages(IReadOnlyList<CanvasImage> images)
    {
        if (images.Count == 0) return;
        if (images.Count == 1) { AddElement(images[0]); return; }
        var keys = _elements.Select(e => e.Key).ToHashSet();
        foreach (var image in images)
        {
            image.Validate();
            if (!keys.Add(image.Key)) throw new ArgumentException("图片元素标识重复。");
        }
        CanvasElement[] added = [.. images];
        int start = _elements.Count;
        _elements.AddRange(added);
        Record(() => _elements.RemoveRange(start, added.Length), () => _elements.AddRange(added),
            $"添加 {added.Length} 张图片", added);
    }

    public void RemoveSelection(HashSet<CanvasElement> elements, HashSet<CanvasEdge> edges)
    {
        var removed = Indexed(_elements, elements.Contains);
        var links = Indexed(_edges, edge => edges.Contains(edge) || elements.Contains(edge.From) || elements.Contains(edge.To));
        if (removed.Length + links.Length == 0) return;
        void Delete()
        {
            for (int i = links.Length - 1; i >= 0; i--) _edges.RemoveAt(links[i].index);
            for (int i = removed.Length - 1; i >= 0; i--) _elements.RemoveAt(removed[i].index);
        }
        Delete();
        Record(() =>
        {
            foreach (var (item, index) in removed) _elements.Insert(index, item);
            foreach (var (link, index) in links) _edges.Insert(index, link);
        }, Delete, $"删除 {removed.Length} 个元素、{links.Length} 条关系",
            removed.Length > 0 ? removed.Select(pair => pair.item).ToArray() :
                links.SelectMany(pair => new[] { pair.item.From, pair.item.To }).Distinct().ToArray());
    }

    private static (T item, int index)[] Indexed<T>(List<T> items, Func<T, bool> include) =>
        items.Select((item, index) => (item, index)).Where(pair => include(pair.item)).ToArray();

    // External changes without a reversible edit must not cross an existing history branch.
    public void MarkChanged() => InvalidateHistory();
}
