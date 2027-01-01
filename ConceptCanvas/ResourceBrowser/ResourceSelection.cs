using System.Windows.Input;
using static ConceptCanvas.ResourceManagement.ResourcePageView;

namespace ConceptCanvas.ResourceManagement;

internal sealed class ResourceSelection
{
    internal HashSet<string> Keys { get; } = [];
    internal int Cursor { get; private set; } = -1;
    internal int Anchor { get; private set; } = -1;

    internal void Reset(IEnumerable<Entry>? keep = null)
    {
        Cursor = Anchor = -1;
        if (keep == null) Keys.Clear();
        else
        {
            var keys = keep.Select(i => i.Key).ToList();
            Keys.IntersectWith(keys);
            Cursor = Anchor = keys.FindIndex(Keys.Contains);
        }
    }

    internal void Select(IReadOnlyList<Entry> entries, int index, ModifierKeys keys)
    {
        if (index < 0 || index >= entries.Count) return;
        Cursor = index;
        bool ctrl = keys.HasFlag(ModifierKeys.Control);
        if (!ctrl) Keys.Clear();
        if (keys.HasFlag(ModifierKeys.Shift) && Anchor >= 0)
        {
            for (int i = Math.Min(index, Anchor); i <= Math.Max(index, Anchor); i++) Keys.Add(entries[i].Key);
        }
        else
        {
            Anchor = index;
            string key = entries[index].Key;
            if (!Keys.Add(key)) Keys.Remove(key);
        }
    }
}
