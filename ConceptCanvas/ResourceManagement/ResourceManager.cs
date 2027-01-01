using System.IO;
using System.Security.Cryptography;
using System.Windows.Media.Imaging;

namespace ConceptCanvas.ResourceManagement;

internal sealed record ImageResource(Guid Id, string Checksum, string Extension, int Width, int Height,
    string RelativePath, string Name)
{
    internal string Folder { get; init; } = "";
    internal string Alias { get; init; } = "";
    internal string Caption => Alias.Length > 0 ? Alias : Name.Length > 0 ? Name : Path.GetFileName(RelativePath);
}

internal sealed partial class ResourceManager
{
    internal event Action? ImagesChanged;

    internal Task MergeAsync(string batch, string hash, ResourceStore.MergeOption[] options, Guid keep) => Task.Run(() =>
    {
        lock (_importGate) Store.Merge(batch, hash, options, keep);
        ImagesChanged?.Invoke();
    });

    internal event Action<Guid>? Used;
    private Task _usage = Task.CompletedTask;
    internal void RememberUse(Guid id)
    {
        _usage = _usage.ContinueWith(_ =>
        {
            try { Store.RecordUse(id); Used?.Invoke(id); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            { System.Diagnostics.Debug.WriteLine(ex); }
        }, TaskScheduler.Default);
    }

    private const int MaxBytes = 32 * 1024 * 1024;
    private static readonly Lazy<ResourceManager> Instance = new(() => new ResourceManager(LibraryRoot.Resolve()));
    internal static ResourceManager Shared => Instance.Value;
    internal string Root { get; }
    internal ResourceStore Store { get; }
    internal ImageCache Cache { get; }
    private readonly object _importGate = new();

    internal ResourceManager(string root)
    {
        Root = Path.TrimEndingDirectorySeparator(Path.GetFullPath(root));
        Store = new ResourceStore(Root);
        Cache = new ImageCache(Load);
    }

    internal static bool Supports(string path) =>
        Path.GetExtension(path).ToLowerInvariant() is ".png" or ".jpg" or ".jpeg" or ".bmp";

    internal Task<ImageResource> ImportAsync(string source, bool independent = false, string? directory = null) => Task.Run(() =>
    {
        lock (_importGate)
        {
            if (!Supports(source)) throw new InvalidDataException("支持 PNG、JPEG 和 BMP。");
            using var input = OpenImage(source);
            var inspected = Inspect(input, Guid.NewGuid(), Path.GetFileName(source));
            if (directory != null)
            {
                directory = directory.Replace('/', Path.DirectorySeparatorChar);
                if (LibraryRoot.Reserved(directory)) throw new IOException("待整理目录仅供系统暂存。");
                LibraryRoot.Managed(Root, directory);
                inspected = inspected with { RelativePath = Path.Combine(directory, Path.GetFileName(inspected.RelativePath)) };
            }
            var resource = independent ? inspected : Store.ByContent(inspected.Checksum, directory) ?? inspected;
            string path = LibraryRoot.ImageFile(Root, resource.RelativePath);
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            if (File.Exists(path))
            {
                VerifyExisting(resource);
                Store.Register(resource);
            }
            else
            {
                Decode(input, resource, 128);
                using var staged = StagedImage.Write(Root, input);
                staged.Publish(path);
                // Restoring a missing file for a pre-existing ID must survive a failed re-registration.
                if (resource != inspected) staged.Commit();
                Store.Register(resource);
                staged.Commit();
            }
            ImagesChanged?.Invoke();
            return resource;
        }
    });

    internal void VerifyExisting(ImageResource image)
    {
        using var file = OpenImage(LibraryRoot.ImageFile(Root, image.RelativePath));
        if (Digest(file) != image.Checksum) throw new IOException("复用目标校验失败。");
    }

    internal static FileStream OpenImage(string path)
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

    internal static ImageResource Inspect(Stream input, Guid id, string name)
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
        return new ImageResource(id, hash, extension, w, h,
            Path.Combine("images", $"{id:N}-{hash}{extension}"), name);
    }

    internal static bool MatchesImageName(ImageResource image, string relative)
    {
        string stored = Path.GetFileNameWithoutExtension(relative).Split('~')[0] + Path.GetExtension(relative);
        bool legacy = image.Checksum.StartsWith(image.Id.ToString("N"), StringComparison.OrdinalIgnoreCase) &&
            string.Equals(stored, image.Checksum + image.Extension, StringComparison.OrdinalIgnoreCase);
        return legacy || string.Equals(stored, Path.GetFileName(image.RelativePath), StringComparison.OrdinalIgnoreCase);
    }

    private BitmapSource Load(Guid id, int level)
    {
        LibraryRoot.Check(Root);
        ImageResource? known;
        bool deleted = false;
        try
        {
            known = Store.Find(id);
            if (known == null) deleted = Store.IsDeleted(id);
        }
        catch (IOException) { known = null; }
        if (deleted)
            throw new FileNotFoundException("图片已移入资源回收站，恢复原图后可重新显示。");
        id = known?.Id ?? id;
        string? relative = known?.RelativePath;
        if ((relative == null || !File.Exists(LibraryRoot.ImageFile(Root, relative))) && Directory.Exists(Root))
        {
            // Old names encode the first 128 hash bits. New names carry the full independent id.
            string prefix = id.ToString("N");
            var matches = LibraryRoot.ImageFiles(Root, prefix + "*").Where(Supports)
                .Where(path => Path.GetFileNameWithoutExtension(path).Split('~')[0].Length is 64 or 97).Take(2).ToArray();
            if (matches.Length == 1) relative = LibraryRoot.RelativeFile(Root, matches[0]);
        }
        if (relative == null) throw new FileNotFoundException("找不到图片资源。");
        using var input = OpenImage(LibraryRoot.ImageFile(Root, relative));
        var image = Inspect(input, id, known?.Name ?? "");
        if (!MatchesImageName(image, relative) || (known != null && image.Checksum != known.Checksum))
            throw new InvalidDataException("图片资源校验失败。");
        var bitmap = Decode(input, image, level);
        if (known != null && known.RelativePath != relative)
        {
            try { Store.RepairPath(known, relative); }
            catch (IOException) { /* The verified copy remains usable in a read-only library. */ }
        }
        if (known == null)
        {
            try { Store.Register(image with { RelativePath = relative }); }
            catch (IOException) { /* A verified file can still be displayed with a read-only index. */ }
        }
        return bitmap;
    }

    internal static ImageResource InspectImport(Stream input,string name)
    {
        var incoming = Inspect(input,Guid.NewGuid(),name);
        Decode(input,incoming,128);
        return incoming;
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
