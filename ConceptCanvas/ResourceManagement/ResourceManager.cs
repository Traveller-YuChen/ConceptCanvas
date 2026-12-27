using System.IO;
using System.Security.Cryptography;
using System.Windows.Media.Imaging;

namespace ConceptCanvas.ResourceManagement;

internal sealed record ImageResource(Guid Id, string Checksum, string Extension, int Width, int Height)
{
    internal string RelativePath => Path.Combine("images", Checksum + Extension);
}

internal sealed class ResourceManager
{
    // A session-local snapshot. Pasting always gives the canvas independent arrays and a new ID.
    private CanvasEditor.CanvasTable? _table;
    internal void CopyTable(CanvasEditor.CanvasTable table) => _table = table.Copy();
    internal CanvasEditor.CanvasTable? TableCopy() => _table?.Copy();

    private const int MaxBytes = 32 * 1024 * 1024;
    private static readonly Lazy<ResourceManager> Instance = new(() => new ResourceManager(DefaultRoot()));
    internal static ResourceManager Shared => Instance.Value;
    internal string Root { get; }
    internal ResourceStore Store { get; }
    internal ImageCache Cache { get; }
    private readonly string _images;
    private readonly object _importGate = new();

    private static string DefaultRoot()
    {
        var path = Environment.GetEnvironmentVariable("CONCEPTCANVAS_RESOURCES");
        return !string.IsNullOrWhiteSpace(path) && Path.IsPathFullyQualified(path)
            ? path : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "ConceptCanvas", "Resources");
    }

    internal ResourceManager(string root)
    {
        Root = Path.TrimEndingDirectorySeparator(Path.GetFullPath(root));
        _images = Path.Combine(Root, "images");
        Store = new ResourceStore(Root);
        Cache = new ImageCache(Load);
    }

    internal static bool Supports(string path) =>
        Path.GetExtension(path).ToLowerInvariant() is ".png" or ".jpg" or ".jpeg" or ".bmp";

    internal Task<ImageResource> ImportAsync(string source) => Task.Run(() =>
    {
        lock (_importGate)
        {
            if (!Supports(source)) throw new InvalidDataException("支持 PNG、JPEG 和 BMP。");
            using var input = Open(source);
            var resource = Inspect(input);
            Directory.CreateDirectory(_images);
            string path = Path.Combine(Root, resource.RelativePath);
            bool exists = File.Exists(path);
            if (exists)
            {
                using var found = Open(path);
                if (Digest(found) != resource.Checksum) throw new InvalidDataException("资源目录中的文件校验失败。");
            }
            else
            {
                // Force a real decode before admitting a new resource.
                Decode(input, resource, 128);
                string temp = Path.Combine(_images, Guid.NewGuid().ToString("N") + ".tmp");
                try
                {
                    input.Position = 0;
                    using (var output = File.Open(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                    {
                        input.CopyTo(output);
                        output.Flush(true);
                    }
                    File.Move(temp, path);
                }
                finally { if (File.Exists(temp)) File.Delete(temp); }
            }
            Store.Register(resource);
            return resource;
        }
    });

    private static FileStream Open(string path)
    {
        var stream = File.Open(path, FileMode.Open, FileAccess.Read, FileShare.Read);
        if (stream.Length is > 0 and <= MaxBytes) return stream;
        stream.Dispose();
        throw new InvalidDataException("图片为空或超过 32 MiB。");
    }

    private static string Digest(Stream input)
    {
        input.Position = 0;
        return Convert.ToHexString(SHA256.HashData(input));
    }

    private static ImageResource Inspect(Stream input)
    {
        string hash = Digest(input);
        input.Position = 0;
        var decoder = BitmapDecoder.Create(input, BitmapCreateOptions.DelayCreation |
            BitmapCreateOptions.IgnoreColorProfile, BitmapCacheOption.None);
        string extension = decoder switch
        {
            PngBitmapDecoder => ".png", JpegBitmapDecoder => ".jpg", BmpBitmapDecoder => ".bmp",
            _ => throw new InvalidDataException("仅支持 PNG、JPEG 和 BMP 图片。")
        };
        var frame = decoder.Frames[0];
        int w = frame.PixelWidth, h = frame.PixelHeight;
        if (w <= 0 || h <= 0 || (long)w * h > 40_000_000)
            throw new InvalidDataException("图片尺寸无效或超过 4000 万像素。");
        return new ImageResource(Guid.ParseExact(hash[..32], "N"), hash, extension, w, h);
    }

    private BitmapSource Load(Guid id, int level)
    {
        // The full hash in the filename keeps resources readable even if the index is lost.
        string? name = null;
        try { name = Path.GetFileName(Store.ImagePath(id)); }
        catch (IOException) { /* The index can be rebuilt independently. */ }
        string prefix = id.ToString("N").ToUpperInvariant();
        string? path = name != null && Supports(name) && name.StartsWith(prefix, StringComparison.Ordinal)
            && Path.GetFileNameWithoutExtension(name).Length == 64 && name[..64].All(Uri.IsHexDigit)
            ? Path.Combine(_images, name) : null;
        bool recover = !File.Exists(path);
        if (recover) path = Directory.EnumerateFiles(_images, prefix + "*").FirstOrDefault(Supports);
        if (path == null) throw new FileNotFoundException("找不到图片资源。");
        using var input = Open(path);
        var image = Inspect(input);
        if (image.Id != id || !string.Equals(Path.GetFileName(path), Path.GetFileName(image.RelativePath),
            StringComparison.OrdinalIgnoreCase)) throw new InvalidDataException("图片资源校验失败。");
        var bitmap = Decode(input, image, level);
        if (recover)
        {
            try { Store.Register(image); }
            catch (IOException) { /* Still display verified files with a read-only index. */ }
        }
        return bitmap;
    }

    private static BitmapSource Decode(Stream input, ImageResource image, int size)
    {
        input.Position = 0;
        var bitmap = new BitmapImage();
        bitmap.BeginInit();
        bitmap.CacheOption = BitmapCacheOption.OnLoad;
        bitmap.CreateOptions = BitmapCreateOptions.IgnoreColorProfile;
        bitmap.StreamSource = input;
        if (image.Width >= image.Height) bitmap.DecodePixelWidth = Math.Min(size, image.Width);
        else bitmap.DecodePixelHeight = Math.Min(size, image.Height);
        bitmap.EndInit();
        bitmap.Freeze();
        return bitmap;
    }
}
