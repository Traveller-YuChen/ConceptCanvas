namespace ConceptCanvas.ResourceManagement;

// Transient across hosts, never written to a resource without explicit Save.
internal sealed class ResourceDrafts
{
    private static readonly Dictionary<Key, Fields> Pending = [];
    internal readonly record struct Key(string? Project, string Folder, Guid Id);
    internal sealed record Fields(string Tags, string Note);
    private Key _current;
    private Fields _original = new("", "");

    internal Fields Open(Key key, string tags, string note)
    {
        _current = key;
        _original = new(tags, note);
        return Pending.GetValueOrDefault(key, _original);
    }

    internal static bool HasPending(Guid id) => Pending.Keys.Any(key => key.Id == id);

    internal bool Has(Key key) => Pending.ContainsKey(key);

    internal void Edit(Key key, string tags, string note)
    {
        var value = new Fields(tags, note);
        if (key == _current && value == _original) Pending.Remove(key);
        else Pending[key] = value;
    }

    internal void Saved(Key key, string tags, string note)
    {
        var saved = new Fields(tags, note);
        if (key == _current) _original = saved;
        if (Pending.GetValueOrDefault(key) == saved) Pending.Remove(key);
    }
}
