using System.IO;

namespace ConceptCanvas.ResourceManagement;

internal sealed partial class ResourceManager
{
    internal async Task<ImportBatch> ScanAsync(string? project, string folder, CancellationToken token,
        Action<string>? progress = null)
    {
        if (project == null && folder is "" or "images")
        {
            var result = await RunJobAsync(Job.Scan, token, progress);
            return result.Batch ?? throw new IOException(result.Detail);
        }
        return await Task.Run(() =>
        {
            lock (_importGate) return Scan(project, folder, token, progress, "手动");
        });
    }

    private ImportBatch Scan(string? project, string folder, CancellationToken token, Action<string>? progress, string source, int retries = 0, Action? retry = null)
    {
        var batch = new ImportBatch(Guid.NewGuid().ToString("N"), DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss"),
            source + "扫描 · " + (project ?? Root) + " / " + folder);
        var files = Store.ListImages(project).Where(image =>
        {
            string path = project != null ? image.Folder : Path.GetDirectoryName(image.RelativePath)!.Replace('\\','/');
            return folder == "" || path == folder || path.StartsWith(folder + "/", StringComparison.OrdinalIgnoreCase);
        }).DistinctBy(i => i.Id).ToList();
        foreach (var image in files) batch.Items.Add(new(image.RelativePath, image.Folder));
        Store.BeginImport(batch);
        var ignored = Store.IgnoredGroups();
        var seen = new Dictionary<string, List<int>>();
        for (int i = 0; i < files.Count; i++)
        {
            if (token.IsCancellationRequested) break;
            var image = files[i];
            progress?.Invoke($"{i + 1} / {files.Count}    {image.Caption}");
            var item = batch.Items[i];
            try
            {
                FileRetry.Run(() => VerifyExisting(image), retries, token, retry);
                string id = image.Id.ToString("N");
                string firstId = "";
                if (!seen.TryGetValue(image.Checksum, out var prior)) seen[image.Checksum] = prior = [];
                ignored.TryGetValue(image.Checksum, out var groups);
                // Earlier items may still need their first visible match.
                foreach (int index in prior)
                {
                    var previous = batch.Items[index];
                    if (groups != null && groups.Any(g => g.Contains(id) && g.Contains(previous.Resource))) continue;
                    if (firstId == "") firstId = previous.Resource;
                    if (previous.Match == "")
                    {
                        batch.Items[index] = previous with { Match = id };
                        Store.SaveImport(batch, index);
                    }
                    if (groups == null) break;
                }
                prior.Add(i);
                batch.Items[i] = item with { Result = "已检查", Resource = image.Id.ToString("N"),
                    Hash = image.Checksum, Match = firstId, Detail = image.Caption };
            }
            catch (OperationCanceledException) { break; }
            catch (Exception ex) { batch.Items[i] = item with { Result = "失败", Detail = ex.Message }; }
            Store.SaveImport(batch, i);
        }
        batch.State = token.IsCancellationRequested ? "已取消" : "扫描完成";
        Store.SaveImport(batch, -1);
        return batch;
    }
}
