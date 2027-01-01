namespace ConceptCanvas.CanvasEditor;

public sealed partial class CanvasPageController
{
    // Each entry costs one slot. Consecutive body changes share their batch by identity.
    private sealed class Batch(CanvasBlockItem node)
    {
        public CanvasBlockItem Node { get; } = node;
    }

    private sealed record Edit(Action Undo, Action Redo, object? Group, object? Original,
        long Time, string Label, CanvasElement[] Targets, BodyDelta? Delta = null);
    internal const string TitleEdit = "修改标题";
    // Head = next operation. Each stack evicts its own farthest entry.
    private readonly LinkedList<Edit> _undo = new();
    private readonly LinkedList<Edit> _redo = new();
    internal const int DefaultCapacity = 1000;
    internal int HistoryCapacity { get; private set; } = DefaultCapacity;
    internal event Action? HistoryChanged;

    internal void ResizeHistory(int capacity)
    {
        if (capacity < 1) throw new ArgumentOutOfRangeException(nameof(capacity));
        if (HistoryCapacity == capacity) return;
        HistoryCapacity = capacity;
        TrimHistory();
        HistoryChanged?.Invoke();
    }

    private void TrimHistory()
    {
        while (_undo.Count > HistoryCapacity)
        {
            _undo.RemoveLast();
            _historyTruncated = true;
        }
        while (_redo.Count > HistoryCapacity) _redo.RemoveLast();
    }

    internal IEnumerable<string> HistoryRows(bool redo)
    {
        foreach (var entry in redo ? _redo : _undo)
        {
            string label = entry.Label;
            if (entry.Delta != null && entry.Group is Batch batch)
                label = batch.Node.Name + " · " + label;
            else if (entry.Targets.Length == 1 && entry.Targets[0] is CanvasBlockItem node && !label.StartsWith(TitleEdit, StringComparison.Ordinal))
                label += " · " + node.Name;
            yield return label;
        }
    }

    internal IReadOnlyList<CanvasElement> HistoryTargets(bool redo) => Top(redo)?.Targets ?? [];
    private bool _historyTruncated;
    private bool _mergeTyping;
    private Batch? _bodySession;

    internal void EndBodySession()
    {
        _bodySession = null;
        BreakTyping();
    }

    protected override Task OnDeactivateAsync()
    {
        EndBodySession();
        return base.OnDeactivateAsync();
    }
    internal int UndoCount => _undo.Count;
    internal int RedoCount => _redo.Count;

    private void StartSavedHistory()
    {
        // The redo stack still starts at the state just written to disk.
        _undo.Clear();
        _historyTruncated = false;
        EndBodySession();
        UpdateSavedState();
    }

    private void InvalidateHistory()
    {
        _undo.Clear();
        _redo.Clear();
        _historyTruncated = true;
        EndBodySession();
        UpdateSavedState();
    }

    private void Push(Edit edit)
    {
        _redo.Clear();
        _undo.AddFirst(edit);
        TrimHistory();
        _bodySession = edit.Group as Batch;
        _mergeTyping = edit.Delta != null;
        UpdateSavedState();
    }

    internal void Record(Action undo, Action redo, string label, CanvasElement[] targets, object? group = null,
        object? original = null, object? current = null)
    {
        long now = Environment.TickCount64;
        var last = _undo.First?.Value;
        if (group != null && _redo.Count == 0 && last != null &&
            Equals(last.Group, group) && now - last.Time < 800)
        {
            _undo.RemoveFirst();
            if (Equals(last.Original, current))
            {
                UpdateSavedState();
                return;
            }
            undo = last.Undo;
            original = last.Original;
        }
        Push(new Edit(undo, redo, group, original, now, label, targets));
    }

    internal void ChangeText(string before, string after, Action<string> set, string label, params CanvasElement[] targets)
    {
        if (before != after) Record(() => set(before), () => set(after), label, targets);
    }

    internal void RefreshHistoryNames() => HistoryChanged?.Invoke();

    private static string DescribeBody(BodyDelta delta)
    {
        static string Preview(string value)
        {
            int n = Math.Min(20, value.Length);
            if (n < value.Length && char.IsHighSurrogate(value[n - 1])) n--;
            return "「" + value[..n].Replace("\r\n", "↵").Replace('\n', '↵').Replace('\r', '↵').Replace('\t', '⇥')
                + (n < value.Length ? "…" : "") + "」";
        }
        if (delta.Removed.Length == 0) return "插入正文 " + Preview(delta.Inserted);
        if (delta.Inserted.Length == 0) return "删除正文 " + Preview(delta.Removed);
        return $"替换正文 {Preview(delta.Removed)} → {Preview(delta.Inserted)}";
    }

    internal void BreakTyping() => _mergeTyping = false;

    internal void RecordBody(CanvasBlockItem node, BodyDelta delta, bool separate)
    {
        if (delta.Removed == delta.Inserted) return;
        long now = Environment.TickCount64;
        var last = _undo.First?.Value;
        var batch = last?.Group as Batch;
        if (batch == null || batch != _bodySession || batch.Node != node) batch = new Batch(node);
        else if (!separate && _mergeTyping && last?.Delta is { } prior &&
            now - last.Time < 800 && prior.Merge(delta) is { } merged)
        {
            _undo.RemoveFirst();
            delta = merged;
        }
        Push(new Edit(() => delta.Apply(node, false), () => delta.Apply(node, true), batch, null, now, DescribeBody(delta), [node], delta));
        if (separate) BreakTyping();
    }

    private Edit? Top(bool redo) => (redo ? _redo : _undo).First?.Value;

    internal CanvasBlockItem? HistoryNode(bool redo) => (Top(redo)?.Group as Batch)?.Node;

    internal bool CanEditBody(CanvasBlockItem node, bool redo)
    {
        if (Top(redo)?.Group is not Batch batch || batch.Node != node) return false;
        // At the seam between two sessions on the same node, only canvas undo can go further.
        return redo || Top(true)?.Group is not Batch newer || newer.Node != node || newer == batch;
    }

    internal bool StepHistory(bool redo, CanvasBlockItem? local, Func<CanvasBlockItem, int, bool> confirm,
        out int? caret, bool singleStep = false)
    {
        caret = null;
        var first = Top(redo);
        if (first == null) return false;
        var batch = first.Group as Batch;
        if (local != null && !CanEditBody(local, redo)) return false;
        if (local == null && !singleStep && batch != null && !redo)
        {
            int count = _undo.TakeWhile(e => e.Group == batch).Count();
            if (!confirm(batch.Node, count) || Top(false) != first) return false;
        }
        if (batch == null) EndBodySession();
        else BreakTyping();
        var source = redo ? _redo : _undo;
        var destination = redo ? _undo : _redo;
        do
        {
            var entry = source.First!;
            var edit = entry.Value;
            if (redo) edit.Redo();
            else edit.Undo();
            // 操作成功后才移动原链表节点，整组回放无需逐项分配新节点。
            source.RemoveFirst();
            destination.AddFirst(entry);
            if (edit.Delta is { } delta)
                caret = delta.Start + (redo ? delta.Inserted.Length : delta.Removed.Length);
        } while (local == null && !singleStep && batch != null && source.First?.Value.Group == batch);
        TrimHistory();
        UpdateSavedState();
        return true;
    }

    private void UpdateSavedState()
    {
        State.LastModifiedTime = DateTime.Now;
        // The oldest reachable state is no longer the saved file after eviction.
        bool saved = !_historyTruncated && _undo.Count == 0;
        bool changed = State.IsSaved != saved;
        if (changed) State.IsSaved = saved;
        HistoryChanged?.Invoke();
        if (changed) NotifyPropertyChanged(nameof(SaveStatus));
    }
}
