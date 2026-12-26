using System.IO;
using System.Text.Json;

namespace ConceptCanvas.CanvasEditor;

internal static class CanvasFile
{
    public const string Extension = ".ccanvas";
    private sealed record Node(Guid Id, string Name, string Body, double X, double Y);
    private sealed record Link(Guid From, Guid To, string Label);
    private sealed record Document(int Version, Node[] Nodes, Link[] Edges, double CenterX, double CenterY, double Zoom);

    public static (List<CanvasBlockItem> Nodes, List<CanvasEdge> Edges, double X, double Y, double Zoom) Read(string path)
    {
        using var stream = File.OpenRead(path);
        Document? doc;
        try { doc = JsonSerializer.Deserialize<Document>(stream); }
        catch (JsonException ex) { throw new InvalidDataException("画布文件损坏或格式不正确。", ex); }
        if (doc == null || doc.Version != 1) throw new InvalidDataException("无法识别此画布版本。");
        if (doc.Nodes == null || doc.Edges == null || !ValidPoint(doc.CenterX, doc.CenterY) ||
            doc.Zoom is < 0.25 or > 4) throw new InvalidDataException("画布数据或视角无效。");

        var nodes = new Dictionary<Guid, CanvasBlockItem>();
        foreach (var item in doc.Nodes)
        {
            if (item == null || item.Id == Guid.Empty || string.IsNullOrWhiteSpace(item.Name) ||
                item.Body == null || !ValidPoint(item.X, item.Y) || nodes.ContainsKey(item.Id))
                throw new InvalidDataException("节点数据无效或标识重复。");
            nodes.Add(item.Id, new CanvasBlockItem
            {
                Id = item.Id, Name = item.Name, Body = item.Body, X = item.X, Y = item.Y
            });
        }
        var edges = new List<CanvasEdge>();
        foreach (var link in doc.Edges)
        {
            if (link == null || link.From == link.To || string.IsNullOrWhiteSpace(link.Label) ||
                !nodes.TryGetValue(link.From, out var from) || !nodes.TryGetValue(link.To, out var to))
                throw new InvalidDataException("关系无效或引用了不存在的节点。");
            edges.Add(new CanvasEdge(from, to, link.Label));
        }
        return (nodes.Values.ToList(), edges, doc.CenterX, doc.CenterY, doc.Zoom);
    }

    private static bool ValidPoint(double x, double y) => double.IsFinite(x) && double.IsFinite(y);

    public static void Write(string path, IReadOnlyList<CanvasBlockItem> nodes, IReadOnlyList<CanvasEdge> edges,
                             double x, double y, double zoom, bool overwrite = true)
    {
        var doc = new Document(1, nodes.Select(n => new Node(n.Id, n.Name, n.Body, n.X, n.Y)).ToArray(),
            edges.Select(e => new Link(e.From.Id, e.To.Id, e.Label)).ToArray(), x, y, Math.Clamp(zoom, 0.25, 4));
        string temp = Path.Combine(Path.GetDirectoryName(Path.GetFullPath(path))!, Path.GetRandomFileName());
        var output = new FileStream(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None);
        try
        {
            using (output)
            {
                JsonSerializer.Serialize(output, doc);
                output.Flush(true);
            }
            File.Move(temp, path, overwrite);
        }
        finally
        {
            if (File.Exists(temp)) File.Delete(temp);
        }
    }
}
