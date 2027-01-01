using static ConceptCanvas.ResourceManagement.ResourcePageView;

namespace ConceptCanvas.ResourceManagement;

internal static class ResourceQuery
{
    internal static bool Matches(string value, string query)
    {
        if (value.Contains(query, StringComparison.OrdinalIgnoreCase)) return true;
        static string Normalize(string text) => text.Normalize(System.Text.NormalizationForm.FormKC)
            .Replace("\u200b","").Replace("\ufeff","");
        return Normalize(value).Contains(Normalize(query), StringComparison.OrdinalIgnoreCase);
    }

    internal static List<Entry> Results(string location, string query, HashSet<string> filters, int order,
        ICollection<string> paths, List<Entry> source, ResourceCatalog catalog, int feed = 0, bool recursive = true)
    {
        bool filtering = filters.Count > 0 || query.Length != 0;
        bool Match(string label) => Matches(label, query);
        var result = new List<Entry>();
        if (location == Quick)
        {
            foreach (var (project, folder) in catalog.Pins.OrderBy(p => p.Path))
            {
                string path = project ? Project + (folder.Length == 0 ? "" : "/" + folder) : FromStorage(folder);
                if (paths.Contains(path) && Match(path) && result.All(r => r.Path != path))
                    result.Add(new Entry("★ " + NameOf(path), path));
            }
            return result;
        }
        if (filters.Count == 0 && location is not (ResourcePageView.Home or Pending or All or Recent))
            result.AddRange(paths.Where(p => p != ResourcePageView.Home && (ParentPath(p) == location || recursive && filtering && p.StartsWith(location + "/")) && Match(NameOf(p)))
                .Select(p => new Entry(NameOf(p), p)));

        bool recent = location == Recent || location == ResourcePageView.Home && !filtering && feed == 0;
        bool InScope(string path) => location is All or ResourcePageView.Home or Recent ? !Virtual(path) :
            location == Pending ? IsPending(path) :
            path == location || recursive && filtering && path.StartsWith(location + "/");
        // Home matches project aliases too, but presents one global original per resource.
        var aliases = location == ResourcePageView.Home && query.Length > 0
            ? source.Where(f => f.Image != null && Virtual(f.Path) && Match(f.Label)).Select(f => f.Image!.Id).ToHashSet() : null;
        var files = source.Where(f => f.Image != null && InScope(f.Path) &&
            (Match(f.Label) || Match(f.Image!.Name) || Match(f.DisplayName) || aliases?.Contains(f.Image.Id) == true) &&
            catalog.Matches(f.Image!.Id, Virtual(f.Path) ? f.Image.Folder : null, filters));
        if (recent)
        {
            var byId = files.ToDictionary(f => f.Image!.Id);
            files = catalog.Recent.Where(byId.ContainsKey).Select(id => byId[id]);
        }
        if (location == ResourcePageView.Home && !filtering && feed == 2)
            files = files.Where(f => catalog.Usage.ContainsKey(f.Image!.Id))
                .OrderByDescending(f => catalog.Usage[f.Image!.Id].Canvases)
                .ThenByDescending(f => catalog.Usage[f.Image!.Id].Uses);
        if (!recent && filters.Count == 0 && (location != ResourcePageView.Home || filtering || feed != 2))
            files = files.Concat(source.Where(f => f.Text != null && InScope(f.Path) && (Match(f.Label) || Match(System.IO.Path.GetFileName(f.Text.Relative)))));
        if (order == 1) files = files.OrderBy(f => f.Label);
        if (order == 2) files = files.OrderByDescending(f => f.Label);
        if (order == 3) files = files.OrderBy(f => f.Extension).ThenBy(f => f.Label);
        if (order == 4) files = files.OrderByDescending(f => f.Image is { } img ? (long)img.Width * img.Height : 0);
        if (order == 5) files = files.OrderByDescending(f => catalog.Usage.GetValueOrDefault(f.Image?.Id ?? Guid.Empty).Canvases)
            .ThenByDescending(f => catalog.Usage.GetValueOrDefault(f.Image?.Id ?? Guid.Empty).Uses);
        if (order is 1 or 2) result.Sort((a,b) => (order == 1 ? 1 : -1) *
            StringComparer.CurrentCultureIgnoreCase.Compare(a.Label,b.Label));
        result.AddRange(files);
        return result;
    }

}
