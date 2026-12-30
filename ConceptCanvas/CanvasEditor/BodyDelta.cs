using System.Windows.Controls;

namespace ConceptCanvas.CanvasEditor;

// Store the changed span only. WPF offsets and string indices both use UTF-16.
internal sealed record BodyDelta(int Start, string Removed, string Inserted)
{
    internal static BodyDelta Capture(string before, string after, ICollection<TextChange> changes)
    {
        if (changes.Count == 1)
        {
            var c = changes.First();
            if (c.Offset + c.RemovedLength <= before.Length && c.Offset + c.AddedLength <= after.Length &&
                before.Length - c.RemovedLength == after.Length - c.AddedLength)
                return new(c.Offset, before.Substring(c.Offset, c.RemovedLength), after.Substring(c.Offset, c.AddedLength));
        }
        // Composite replacements may report several spans in one TextChanged event.
        int start = 0, end = 0, length = Math.Min(before.Length, after.Length);
        while (start < length && before[start] == after[start]) start++;
        while (end < length - start && before[^(end + 1)] == after[^(end + 1)]) end++;
        return new(start, before[start..^end], after[start..^end]);
    }

    internal BodyDelta? Merge(BodyDelta next)
    {
        if (Removed.Length == 0 && next.Removed.Length == 0 && next.Start == Start + Inserted.Length)
            return new(Start, "", Inserted + next.Inserted);
        if (Inserted.Length != 0 || next.Inserted.Length != 0) return null;
        if (next.Start == Start) return new(Start, Removed + next.Removed, "");
        if (next.Start + next.Removed.Length == Start) return new(next.Start, next.Removed + Removed, "");
        return null;
    }

    internal void Apply(CanvasBlockItem node, bool redo)
    {
        var remove = redo ? Removed : Inserted;
        var insert = redo ? Inserted : Removed;
        node.Body = string.Concat(node.Body.AsSpan(0, Start), insert.AsSpan(), node.Body.AsSpan(Start + remove.Length));
    }
}
