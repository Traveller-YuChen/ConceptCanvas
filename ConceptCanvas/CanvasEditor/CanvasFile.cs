using System.IO;
using System.Security.Cryptography;
using ConceptCanvas.Workspace;
using CommitMode = ConceptCanvas.Workspace.DocumentFileWriter.CommitMode;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace ConceptCanvas.CanvasEditor;

internal static class CanvasFile
{
    public const string Extension = ".ccanvas";
    internal sealed record Snapshot(Guid CanvasId, CanvasElement[] Elements, List<CanvasEdge> Edges,
        double X, double Y, double Zoom)
    {
        public IReadOnlyList<CanvasBlockItem> Nodes => Elements.OfType<CanvasBlockItem>().ToArray();
    }

    private sealed record LegacyLink(Guid From, Guid To, string Label);
    private sealed record LegacyDocument(CanvasBlockItem[] Nodes, LegacyLink[] Edges,
        double CenterX, double CenterY, double Zoom);
    private sealed record Link(ElementKey From, ElementKey To, string Label);
    private sealed record Document(int Version, Guid CanvasId, CanvasElement[] Elements, Link[] Edges,
        double CenterX, double CenterY, double Zoom);

    public static Snapshot Read(string path)
    {
        using var stream = File.OpenRead(path);
        return Parse(stream);
    }

    internal static (Snapshot Data, DocumentVersion Version) ReadVersioned(string path)
    {
        using var stream = File.OpenRead(path);
        using var hash = SHA256.Create();
        using var input = new CryptoStream(stream, hash, CryptoStreamMode.Read);
        var data = Parse(input);
        var version = new DocumentVersion(Convert.ToHexString(hash.Hash!));
        for (int i = 0; i < data.Edges.Count; i++) data.Edges[i].Origin = (version, i);
        return (data, version);
    }

    private static Snapshot Parse(Stream stream)
    {
        try
        {
            using var json = JsonDocument.Parse(stream);
            var root = json.RootElement;
            if (root.ValueKind != JsonValueKind.Object || !root.TryGetProperty("Version", out var version) ||
                version.ValueKind != JsonValueKind.Number || !version.TryGetInt32(out int number))
                throw new InvalidDataException("缺少画布版本。");
            var doc = number switch
            {
                1 => Upgrade(root.Deserialize<LegacyDocument>()!),
                2 => root.Deserialize<Document>()!,
                _ => throw new InvalidDataException("无法识别此画布版本。")
            };
            return Resolve(doc);
        }
        catch (Exception ex) when (ex is JsonException or NotSupportedException)
        {
            throw new InvalidDataException("画布文件损坏或元素类型无法识别。", ex);
        }
    }

    // Legacy endpoints always refer to concepts. Reading never rewrites the source file.
    private static Document Upgrade(LegacyDocument old)
    {
        if (old.Nodes == null || old.Edges == null || old.Edges.Any(e => e == null))
            throw new InvalidDataException("旧画布缺少节点或关系。");
        var links = old.Edges.Select(e => new Link(new(ElementType.Concept, e.From),
            new(ElementType.Concept, e.To), e.Label)).ToArray();
        return new Document(2, Guid.NewGuid(), old.Nodes, links, old.CenterX, old.CenterY, old.Zoom);
    }

    // Preserve legacy and unrecognized files byte-for-byte. A v2 copy gets its own identity.
    internal static void Copy(string source, string destination)
    {
        JsonObject? doc = null;
        try
        {
            using var input = File.OpenRead(source);
            doc = JsonNode.Parse(input) as JsonObject;
        }
        catch (JsonException) { }
        if (doc?["Version"] is not JsonValue version ||
            !version.TryGetValue<int>(out int number) || number != 2 || doc["CanvasId"] == null)
        {
            File.Copy(source, destination);
            return;
        }
        doc["CanvasId"] = Guid.NewGuid();
        using var output = File.Open(destination, FileMode.CreateNew, FileAccess.Write, FileShare.None);
        JsonSerializer.Serialize(output, doc);
    }

    private static Snapshot Resolve(Document doc)
    {
        if (doc.Version != 2 || doc.CanvasId == Guid.Empty || doc.Elements == null || doc.Edges == null ||
            !double.IsFinite(doc.CenterX) || !double.IsFinite(doc.CenterY) ||
            !double.IsFinite(doc.Zoom) || doc.Zoom is < 0.25 or > 4)
            throw new InvalidDataException("画布数据或视角无效。");

        var index = new Dictionary<ElementKey, CanvasElement>();
        foreach (var item in doc.Elements)
        {
            if (item == null || !index.TryAdd(item.Key, item))
                throw new InvalidDataException("画布元素缺失或同类型标识重复。");
            item.Validate();
        }
        var edges = new List<CanvasEdge>();
        foreach (var link in doc.Edges)
        {
            if (link == null || link.From == link.To || string.IsNullOrWhiteSpace(link.Label) ||
                !index.TryGetValue(link.From, out var from) || !index.TryGetValue(link.To, out var to))
                throw new InvalidDataException("关系无效或引用了不存在的元素。");
            edges.Add(new CanvasEdge(from, to, link.Label));
        }
        return new Snapshot(doc.CanvasId, doc.Elements, edges, doc.CenterX, doc.CenterY, doc.Zoom);
    }

    public static DocumentVersion Write(string path, IReadOnlyList<CanvasElement> elements, IReadOnlyList<CanvasEdge> edges,
                             double x, double y, double zoom, bool overwrite = true, Guid? canvasId = null,
                             DocumentVersion? expected = null)
    {
        var doc = new Document(2, canvasId ?? Guid.NewGuid(), elements.ToArray(),
            edges.Select(e => new Link(e.From.Key, e.To.Key, e.Label)).ToArray(), x, y, Math.Clamp(zoom, 0.25, 4));
        Resolve(doc);
        var mode = !overwrite || expected?.Missing == true ? CommitMode.CreateNew
            : expected != null ? CommitMode.ReplaceExisting : CommitMode.MoveOverwrite;
        using var hash = SHA256.Create();
        DocumentFileWriter.Write(path, mode, output =>
        {
            using var hashing = new CryptoStream(output, hash, CryptoStreamMode.Write, leaveOpen: true);
            JsonSerializer.Serialize(hashing, doc);
        }, expected);
        return new DocumentVersion(Convert.ToHexString(hash.Hash!));
    }
}
