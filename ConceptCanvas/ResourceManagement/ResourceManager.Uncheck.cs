using System.IO;

namespace ConceptCanvas.ResourceManagement;

internal sealed partial class ResourceManager
{
    internal async Task<ResourceStore.OrganizeResult> OrganizeAsync(CancellationToken token)
    {
        var result = await RunJobAsync(Job.Uncheck, token);
        return result.Organized ?? throw new IOException(result.Detail);
    }

    private void TryOrganize(CancellationToken token)
    {
        try
        {
            if (Store.ReachedThreshold(2)) RunJob(Job.Uncheck, "数量", token, DateTime.Now);
        }
        catch (Exception ex) { System.Diagnostics.Trace.TraceError(ex.ToString()); }
    }
}
