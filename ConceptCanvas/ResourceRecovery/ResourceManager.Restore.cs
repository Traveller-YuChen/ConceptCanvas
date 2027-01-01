using System.IO;

namespace ConceptCanvas.ResourceManagement;

internal sealed partial class ResourceManager
{
    internal Task RestoreDocumentAsync(ResourceStore.Document document) => Task.Run(() =>
    {
        lock (_importGate) Store.RestoreDocument(document);
        ImagesChanged?.Invoke();
    });
}
