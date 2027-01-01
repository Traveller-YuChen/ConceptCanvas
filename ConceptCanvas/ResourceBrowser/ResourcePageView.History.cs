using ConceptCanvas.Dialogs;
using System.IO;
using System.Windows.Input;
using Change = ConceptCanvas.ResourceManagement.ResourceStore.Change;

namespace ConceptCanvas.ResourceManagement;

public partial class ResourcePageView
{
    private sealed record Operation(string Label, ResourceManager Manager, Change[] Changes,
        string BeforePictures, string AfterPictures);
    private readonly List<Operation> _undo = [], _redo = [];

    private void Record(string label, params Change?[] changes) => RecordBatch(label,
        changes.OfType<Change>().ToArray(),BrowserPreferences.Current.PictureFolder);

    private void RecordBatch(string label, Change[] changes, string pictures)
    {
        if (changes.Length == 0) return;
        _undo.Add(new(label,ResourceManager.Shared,changes,pictures,BrowserPreferences.Current.PictureFolder));
        if (_undo.Count > 100) _undo.RemoveAt(0);
        _redo.Clear();
    }

    private void ForgetHistory()
    {
        _undo.Clear();
        _redo.Clear();
    }

    private async Task ProjectEdit(string label,string project,Action edit)
    {
        var store = ResourceManager.Shared.Store;
        var change = await Task.Run(() =>
        {
            var before = store.ProjectSnapshot(project);
            edit();
            return store.ProjectChange(before,store.ProjectSnapshot(project));
        });
        if (_project == project) Record(label,change);
    }

    internal async Task ReplayAsync(bool redo)
    {
        if (_busy || _slot >= 0) return;
        var from = redo ? _redo : _undo;
        var to = redo ? _undo : _redo;
        if (from.Count == 0) { Status.Text = redo ? "没有可重做的操作" : "没有可撤销的操作"; return; }
        var operation = from[^1];
        if (operation.Manager != ResourceManager.Shared) { ForgetHistory(); return; }
        _busy = true;
        string verb = redo ? "重做" : "撤销";
        try
        {
            var steps = redo ? operation.Changes : operation.Changes.Reverse().ToArray();
            RequireClosed(steps.SelectMany(c => c.Documents ?? []));
            var ids = steps.SelectMany(c => c.Images ?? []).Distinct().ToArray();
            if (ids.Any(ResourceDrafts.HasPending)) throw new IOException("请先保存相关属性草稿。");
            string expected = redo ? operation.BeforePictures : operation.AfterPictures;
            string pictures = redo ? operation.AfterPictures : operation.BeforePictures;
            if (expected != pictures && BrowserPreferences.Current.PictureFolder != expected)
                throw new IOException("默认图片目录已更改。");
            await operation.Manager.ReplayAsync(() =>
            {
                var done = new Stack<Change>();
                try
                {
                    foreach (var step in steps) { step.Apply(redo); done.Push(step); }
                }
                catch
                {
                    foreach (var step in done) step.Apply(!redo);
                    throw;
                }
            },ids);
            if (from.Count == 0 || from[^1] != operation) return;
            from.RemoveAt(from.Count-1);
            to.Add(operation);
            if (pictures != expected) BrowserPreferences.Save(BrowserPreferences.Current with { PictureFolder = pictures });
            _clipboard = null;
            await ReloadAsync($"已{verb} · {operation.Label}");
            Cards.Focus();
        }
        catch (Exception ex) { Status.Text = $"{verb}未完成 · {ex.Message}"; }
        finally { _busy = false; }
    }

    private void AddHistory(System.Windows.Controls.ContextMenu menu)
    {
        foreach (bool redo in new[] { false,true })
        {
            var op = (redo ? _redo : _undo).LastOrDefault();
            var item = PanelMenu.Item((redo ? "重做" : "撤销") + (op == null ? "" : " · " + op.Label),
                !_busy && op != null,redo ? "Ctrl+Y" : "Ctrl+Z");
            item.Click += async (_,_) => await ReplayAsync(redo);
            menu.Items.Add(item);
        }
    }

    private static Change TransferGlobal(ResourceStore store, Entry entry,string destination,bool copy,string? rename)
    {
        string source = Relative(entry.Path);
        if (entry.Text is {} doc)
        {
            var next = store.TransferDocument(doc,null,null,destination,copy,rename);
            if (copy) return store.ArchiveChange(true,[],text:next);
            return new(redo =>
            {
                var target = redo ? next : doc;
                store.TransferDocument(redo ? doc : next,null,null,target.Directory,false,target.Name);
            },[doc,next]);
        }
        if (!copy && IsPending(entry.Path) && entry.Image is {} pending)
            return store.MoveFromPending(pending,source,destination);
        var result = store.Transfer(null,null,source,destination,entry.Image,copy,rename);
        if (entry.Image is {} old && result.Image is {} image)
        {
            if (copy) return store.ArchiveChange(true,store.PlanTrash([image]));
            return new(redo => store.Transfer(null,null,redo ? source : destination,redo ? destination : source,
                redo ? old : image,false,redo ? image.Caption : old.Caption,redo ? image : old),Images:[old.Id]);
        }
        string targetPath = result.Path;
        var plan = store.InspectFolder(null,targetPath);
        if (copy) return store.ArchiveChange(true,plan.Images,plan);
        var documents = plan.Texts.Concat(plan.Texts.Select(d => d with { Relative = source + d.Relative[targetPath.Length..] })).ToArray();
        return new(redo =>
        {
            string path = redo ? source : targetPath;
            string next = redo ? targetPath : source;
            var now = store.InspectFolder(null,path);
            if (!now.Images.Select(i=>i.Image.Id).SequenceEqual(plan.Images.Select(i=>i.Image.Id)) ||
                !now.Texts.Select(i=>i.Id).SequenceEqual(plan.Texts.Select(i=>i.Id)) || now.Paths.Length != plan.Paths.Length)
                throw new IOException("子库内容已经改变。");
            store.Transfer(null,null,path,ParentPath(next),null,false,NameOf(next));
        },documents,plan.Images.Select(p=>p.Image.Id).ToArray());
    }
}
