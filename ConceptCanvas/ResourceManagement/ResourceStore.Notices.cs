using System.IO;

namespace ConceptCanvas.ResourceManagement;

internal sealed record Notice(string Id, DateTime Created, string Source, string Summary, string Target,
    string Key, string Stamp, bool Automatic, bool Unread)
{
    public string Caption => $"{(Unread ? "●  " : "")}{Source}  ·  {Created.ToLocalTime():MM-dd HH:mm:ss}";
    public string ActionLabel => Target switch
    {
        "duplicates" => "查看重复组",
        "errors" => "查看失败项",
        "batch" => "查看批次",
        "recycle" => "查看回收站",
        "audit" => "查看检查结果",
        _ => "查看任务"
    };
}

internal sealed partial class ResourceStore
{
    internal event Action<Notice>? NoticePosted;

    private static void EnsureNotices(Sqlite db) => db.Run("""
        CREATE TABLE IF NOT EXISTS Notices(Id TEXT PRIMARY KEY, Created TEXT, Source TEXT, Summary TEXT,
            Target TEXT, TargetKey TEXT, Stamp TEXT, Automatic INTEGER, Unread INTEGER)
        """);

    private static void InsertNotice(Sqlite db, Notice notice)
    {
        EnsureNotices(db);
        db.Run("INSERT INTO Notices VALUES(?,?,?,?,?,?,?,?,1)", notice.Id, Stamp(notice.Created), notice.Source,
            notice.Summary, notice.Target, notice.Key, notice.Stamp, notice.Automatic ? "1" : "0");
    }

    internal void Publish(string source, string summary, string target, string key, string stamp, bool automatic)
    {
        // Delivery failures must not change the result of an already committed operation.
        try
        {
            var notice = new Notice(Guid.NewGuid().ToString("N"), DateTime.UtcNow, source, summary,
                target, key, stamp, automatic, true);
            using var db = Open();
            InsertNotice(db, notice);
            NoticePosted?.Invoke(notice);
        }
        catch (Exception ex) { System.Diagnostics.Trace.TraceError(ex.ToString()); }
    }

    internal void NotifyImport(ImportBatch batch)
    {
        int failed = batch.Items.Count(i => i.Result == "失败");
        int duplicates = batch.Items.Count(i => i.Match != "");
        int completed = batch.Items.Count(i => i.Result is "导入" or "替换" or "复用");
        string state = batch.State == "已取消" ? "导入已取消" : "导入完成";
        Publish("图片导入", $"{state} · 成功 {completed} 项，失败 {failed} 项，重复 {duplicates} 项",
            failed > 0 ? "errors" : duplicates > 0 ? "duplicates" : "batch", batch.Id, "", failed > 0);
    }

    internal List<Notice> Notices()
    {
        List<Notice> rows = [];
        if (!File.Exists(_path)) return rows;
        using var db = Open();
        EnsureNotices(db);
        db.Query("""
            SELECT Id,Created,Source,Summary,Target,TargetKey,Stamp,Automatic,Unread FROM Notices
            ORDER BY Created DESC,rowid DESC
            """, c => rows.Add(new(c(0), Time(c(1)) ?? DateTime.MinValue, c(2), c(3), c(4), c(5), c(6),
                c(7) == "1", c(8) == "1")));
        return rows;
    }

    internal void UpdateNotices(string? id, bool delete)
    {
        using var db = Open();
        EnsureNotices(db);
        db.Run(delete ? "DELETE FROM Notices WHERE ?='' OR Id=?" :
            "UPDATE Notices SET Unread=0 WHERE ?='' OR Id=?", id ?? "", id ?? "");
    }

    internal BatchHeader? NoticeBatch(string id)
    {
        using var db = Open();
        EnsureImports(db);
        BatchHeader? header = null;
        db.Query("""
            SELECT b.Id,b.Target,COALESCE(s.Summary,b.Created || ' · ' || b.State),s.HasMatches
            FROM ImportBatches b LEFT JOIN ImportSummaries s ON s.Batch=b.Id WHERE b.Id=?
            """, c => header = new(c(0), c(1), c(2), c(3) == "1"), id);
        return header;
    }
}
