using static ConceptCanvas.ResourceManagement.ResourcePageView;

namespace ConceptCanvas.ResourceManagement;

internal static class ResourceQuery
{
    internal static List<Entry> Results(string location, string query, HashSet<string> filters, int order,
        ICollection<string> paths, List<Entry> source, ResourceCatalog catalog)
    {
        bool filtering = filters.Count > 0 || query.Length != 0;
        bool Match(string label) => label.Contains(query, StringComparison.CurrentCultureIgnoreCase);
        var result = new List<Entry>();
        if (location == Quick || location == ResourcePageView.Home && !filtering)
        {
            if (location == ResourcePageView.Home)
                result.AddRange(paths.Where(p => p != ResourcePageView.Home && ParentPath(p) == ResourcePageView.Home)
                    .Select(p => new Entry(p, p)));
            foreach (var (project, folder) in catalog.Pins.OrderBy(p => p.Path))
            {
                string path = (project ? Project : Global) + (folder.Length == 0 ? "" : "/" + folder);
                if (paths.Contains(path) && Match(path) && result.All(r => r.Path != path))
                    result.Add(new Entry("★ " + NameOf(path), path));
            }
            if (location == Quick) return result;
        }
        else if (filters.Count == 0)
            result.AddRange(paths.Where(p => p != ResourcePageView.Home && ParentPath(p) == location && Match(NameOf(p)))
                .Select(p => new Entry(NameOf(p), p)));

        bool recent = location == Recent || location == ResourcePageView.Home && !filtering;
        bool InScope(string path) => location is All or ResourcePageView.Home or Recent ? path.StartsWith(Global + "/") :
            path == location || filtering && path.StartsWith(location + "/");
        var files = source.Where(f => InScope(f.Path) && Match(f.Label) &&
            catalog.Matches(f.Image!.Id, Virtual(f.Path) ? f.Image.Folder : null, filters));
        if (recent)
        {
            var byId = files.ToDictionary(f => f.Image!.Id);
            files = catalog.Recent.Where(byId.ContainsKey).Select(id => byId[id]);
            if (location == ResourcePageView.Home) files = files.Take(6);
        }
        if (order == 1) files = files.OrderBy(f => f.Label);
        if (order == 2) files = files.OrderByDescending(f => f.Label);
        result.AddRange(files);
        return result;
    }

}
