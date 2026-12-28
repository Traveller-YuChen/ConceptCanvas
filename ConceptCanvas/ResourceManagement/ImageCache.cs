using System.Windows.Media.Imaging;

namespace ConceptCanvas.ResourceManagement;

internal sealed class ImageCache(Func<Guid, int, BitmapSource> decode, long budget = 256L * 1024 * 1024)
{
    private readonly record struct Key(Guid Id, int Size, long Version);
    private readonly Dictionary<Guid, long> _versions = [];

    internal void Invalidate(Guid id)
    {
        lock (_ready)
        {
            _versions[id] = _versions.GetValueOrDefault(id) + 1;
            foreach (var key in _ready.Keys.Where(k => k.Id == id).ToArray())
            {
                var node = _ready[key];
                _used -= node.Value.Bytes;
                _recent.Remove(node);
                _ready.Remove(key);
            }
        }
    }
    private sealed record Entry(Key Key, BitmapSource Bitmap, long Bytes);
    private readonly Dictionary<Key, LinkedListNode<Entry>> _ready = new();
    private readonly LinkedList<Entry> _recent = new();
    private readonly Dictionary<Key, Task<BitmapSource>> _loading = new();
    private readonly SemaphoreSlim _workers = new(2);
    private long _used;

    internal static int Level(double pixels) => pixels switch
    {
        <= 128 => 128, <= 256 => 256, <= 512 => 512, <= 1024 => 1024, _ => 2048
    };

    internal Task<BitmapSource> GetAsync(Guid id, double pixels)
    {
        lock (_ready)
        {
            var key = new Key(id, Level(pixels), _versions.GetValueOrDefault(id));
            if (_ready.TryGetValue(key, out var node))
            {
                _recent.Remove(node);
                _recent.AddFirst(node);
                return Task.FromResult(node.Value.Bitmap);
            }
            if (_loading.TryGetValue(key, out var pending)) return pending;
            return _loading[key] = Task.Run(() => LoadAsync(key));
        }
    }

    private async Task<BitmapSource> LoadAsync(Key key)
    {
        await _workers.WaitAsync().ConfigureAwait(false);
        try
        {
            var bitmap = decode(key.Id, key.Size);
            long bytes = (long)bitmap.PixelHeight * ((bitmap.PixelWidth * Math.Max(32, bitmap.Format.BitsPerPixel) + 31) / 32 * 4);
            lock (_ready)
            {
                if (key.Version != _versions.GetValueOrDefault(key.Id)) return bitmap;
                _ready[key] = _recent.AddFirst(new Entry(key, bitmap, bytes));
                _used += bytes;
                while (_used > budget && _recent.Last is { } last)
                {
                    _recent.RemoveLast();
                    _ready.Remove(last.Value.Key);
                    _used -= last.Value.Bytes;
                }
            }
            return bitmap;
        }
        finally
        {
            lock (_ready) _loading.Remove(key);
            _workers.Release();
        }
    }
}
