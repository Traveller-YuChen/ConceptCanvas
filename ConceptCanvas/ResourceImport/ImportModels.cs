namespace ConceptCanvas.ResourceManagement;

internal enum FolderChoice { Merge, Rename, Skip }

internal sealed record ImportItem(string Source, string Folder, string Result = "未执行", string Detail = "",
    string Hash = "", string Match = "", string Resource = "", string MatchPath = "", string? OriginalName = null,
    bool EmptyFolder = false, string? Destination = null, string? RetryData = null, string? PreviousId = null)
{
    [System.Text.Json.Serialization.JsonIgnore]
    internal ImportPlan? Retry => RetryData == null ? null :
        System.Text.Json.JsonSerializer.Deserialize<ImportPlan>(RetryData);
}
internal sealed record ImportBatch(string Id, string Created, string Target)
{
    internal List<ImportItem> Items { get; } = [];
    internal List<ResourceStore.Change> Changes { get; } = [];
    internal string State { get; set; } = "未完成";
    internal string Summary => $"{Created}  ·  {State}  ·  成功 {Items.Count(i => i.Result is "导入" or "替换" or "复用" or "已检查")}" +
        $"  跳过 {Items.Count(i => i.Result == "跳过")}  失败 {Items.Count(i => i.Result == "失败")}" +
        $"  未执行 {Items.Count(i => i.Result == "未执行")}  重复 {Items.Count(i => i.Match != "")} 项 / " +
        $"{Items.Where(i => i.Match != "").Select(i => i.Hash).Distinct().Count()} 组";
    public override string ToString() => Summary;
}

internal enum ImportChoice { Cancel, Skip, Rename, Replace, Reuse, Keep }
internal sealed record Decision(ImportChoice Choice, string Name = "", bool Repeat = false);
internal sealed record ImportConflict(string Kind, string Source, ImageResource Incoming, ImageResource Existing,
    string Comparison, string Suggested, bool Project, bool CanReuse, bool CanReplace);
internal sealed record ImportPlan(string[] Paths, string? Project, string Folder, bool Flatten,
    BrowserPreferences Settings, string? Storage = null, bool Automatic = false, bool TopOnly = false,
    string[]? Types = null, ImportChoice? OnName = null, ImportChoice? OnDuplicate = null);
