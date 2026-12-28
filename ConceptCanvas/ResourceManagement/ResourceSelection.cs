using System.Windows.Input;
using static ConceptCanvas.ResourceManagement.ResourcePageView;

namespace ConceptCanvas.ResourceManagement;

internal sealed class ResourceSelection
{
    internal HashSet<string> Keys { get; } = [];
    internal int Anchor { get; private set; } = -1;

    internal void Reset(IEnumerable<Entry>? keep = null)
    {
        Anchor = -1;
        if (keep == null) Keys.Clear();
        else Keys.IntersectWith(keep.Select(i => i.Key));
    }

    internal void Select(IReadOnlyList<Entry> entries, int index, ModifierKeys keys)
    {
        if (index < 0 || index >= entries.Count) return;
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
