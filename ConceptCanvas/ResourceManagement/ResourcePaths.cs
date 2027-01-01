namespace ConceptCanvas.ResourceManagement;

internal static class ResourcePaths
{
    internal const string Global = "全局资源库", Pending = "待整理";

    internal static string FromStorage(string path)
    {
        path = path.Replace('\\','/');
        if (LibraryRoot.Reserved(path)) return Pending + path["images/Uncheck".Length..];
        return path.StartsWith("images/") ? Global + path[6..] : Global;
    }

    internal static string Join(string path, string part) => path.Length == 0 ? part :
        part.Length == 0 ? path : path + "/" + part;
}
