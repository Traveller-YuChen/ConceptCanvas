using System.IO;

namespace ConceptCanvas.ResourceManagement;

// Own only files created by this operation, until the index commit succeeds.
internal sealed class StagedImage : IDisposable
{
    private readonly string _temporary;
    private string? _published;

    private StagedImage(string temporary) => _temporary = temporary;

    internal static StagedImage Write(string root, Stream input, CancellationToken token = default, ManualResetEventSlim? pause = null)
    {
        string path = LibraryRoot.Managed(root, $"images/{Guid.NewGuid():N}.tmp");
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        var staged = new StagedImage(path);
        var output = File.Open(path, FileMode.CreateNew, FileAccess.Write, FileShare.None);
        try
        {
            using (output)
            {
                input.Position = 0;
                byte[] buffer = new byte[81920];
                int n;
                while ((n = input.Read(buffer)) > 0)
                {
                    pause?.Wait(token);
                    token.ThrowIfCancellationRequested();
                    output.Write(buffer,0,n);
                }
                output.Flush(true);
            }
            return staged;
        }
        catch { File.Delete(path); throw; }
    }

    internal void Publish(string target)
    {
        File.Move(_temporary, target);
        _published = target;
    }

    internal void Replace(string target, string preserved)
    {
        File.Replace(_temporary, target, preserved);
        _committed = true;
    }

    internal void Commit() => _committed = true;
    private bool _committed;
    public void Dispose()
    {
        if (!_committed) File.Delete(_published ?? _temporary);
    }
}
