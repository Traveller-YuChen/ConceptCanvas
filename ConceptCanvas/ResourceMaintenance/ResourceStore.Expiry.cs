using System.IO;
using System.Text.Json;

namespace ConceptCanvas.ResourceManagement;

internal sealed partial class ResourceStore
{
    private static void EnsureWarnings(Sqlite db)
    {
        EnsureImports(db);
        db.Run("CREATE TABLE IF NOT EXISTS RecycleWarnings(Backup TEXT PRIMARY KEY, Snapshot TEXT, GroupId TEXT, Warned TEXT)");
        db.Run("""
            CREATE TRIGGER IF NOT EXISTS ForgetWarning AFTER DELETE ON OldImages
            BEGIN DELETE FROM RecycleWarnings WHERE Backup=OLD.Backup; END
            """);
    }

    internal HashSet<string> WarnedLeaves(string group)
    {
        using var db = Open();
        EnsureWarnings(db);
        HashSet<string> leaves = [];
        db.Query("SELECT Backup FROM RecycleWarnings JOIN OldImages USING(Backup) WHERE GroupId=?",
            c => leaves.Add(c(0)), group);
        return leaves;
    }

    private sealed record Archive(string Leaf, string Batch, string Data, string Created);

    private static DateTime Expiry(string created, int days)
    {
        // Early replacement batches used local time without an offset.
        if (!DateTime.TryParseExact(created, ["O", "yyyy-MM-dd HH:mm:ss"],
            System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.RoundtripKind, out var time)
            || time.Year < 2000 || time.Year > 9988) throw new IOException("入站时间无效");
        return time.ToUniversalTime().AddDays(days);
    }

    internal JobResult ExpireBackups(JobPlan plan, TimeProvider clock, CancellationToken token, Action retry)
    {
        if (plan.Id != Job.Recycle || !plan.Enabled || plan.Retention is < 1 or > 3650)
            return new("已跳过", "回收站清理未启用或期限无效");
        using var db = Open();
        EnsureWarnings(db);
        List<Archive> rows = [];
        db.Query("SELECT Backup,Batch,Original,Created FROM OldImages",
            c => rows.Add(new(c(0), c(1), c(2), c(3))));
        List<(Archive Row, string Snapshot)> pending = [];
        List<string> errors = [];
        int removed = 0, kept = 0, warned = 0;
        DateTime Now() => clock.GetUtcNow().UtcDateTime;
        bool Exists(Archive row) => db.Run("SELECT 1 FROM OldImages WHERE Backup=? AND Batch=? AND Original=? AND Created=?",
            row.Leaf, row.Batch, row.Data, row.Created) != null;
        void CheckPlan()
        {
            token.ThrowIfCancellationRequested();
            if (Plan(db, Job.Recycle) != plan) throw new OperationCanceledException();
        }

        void Inspect(Archive row)
        {
            var due = Expiry(row.Created, plan.Retention);
            if (due > Now().AddDays(1)) return;
            bool committed = false;
            db.Run("BEGIN IMMEDIATE");
            try
            {
                CheckPlan();
                if (!Exists(row)) return;
                var image = JsonSerializer.Deserialize<ImageResource>(row.Data);
                if (image == null || image.Id == Guid.Empty || string.IsNullOrEmpty(row.Batch) ||
                    string.IsNullOrEmpty(image.RelativePath)) throw new IOException("备份索引无效");
                LibraryRoot.ImageFile(root, image.RelativePath);
                string id = image.Id.ToString("N");
                string? kind = db.Run("SELECT Kind FROM Resources WHERE Id=?", id);
                string? path = db.Run("SELECT Path FROM Resources WHERE Id=?", id);
                if (kind is not ("Deleted" or "Redirect" or "Image") || string.IsNullOrEmpty(path))
                    throw new IOException("关联资源状态无效");
                if (kind == "Deleted" && path == row.Leaf &&
                    db.Run("""
                        SELECT 1 FROM ProjectImages WHERE ResourceId=? UNION ALL
                        SELECT 1 FROM Refs WHERE ResourceId=? UNION ALL
                        SELECT 1 FROM Resources WHERE Kind='Redirect' AND Path=? LIMIT 1
                        """, id, id, id) != null)
                {
                    db.Run("DELETE FROM RecycleWarnings WHERE Backup=?", row.Leaf);
                    db.Run("COMMIT");
                    committed = true;
                    kept++;
                    return;
                }
                string file = LibraryRoot.BackupFile(root, row.Leaf);
                using var input = File.Open(file, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete);
                if (input.Length is <= 0 or > 32 * 1024 * 1024) throw new IOException("备份大小异常");
                var actual = ResourceManager.Inspect(input, image.Id, image.Caption);
                if (actual.Checksum != image.Checksum || actual.Width != image.Width || actual.Height != image.Height)
                    throw new IOException("备份内容异常");
                string snapshot = JsonSerializer.Serialize(new { row, kind, path, modified = File.GetLastWriteTimeUtc(file) });
                var sent = Time(db.Run("SELECT Warned FROM RecycleWarnings WHERE Backup=? AND Snapshot=?",
                    row.Leaf, snapshot) ?? "");
                if (sent is not { Kind: DateTimeKind.Utc })
                {
                    pending.Add((row, snapshot));
                    return;
                }
                if (Now() < due || Now() - sent.Value < TimeSpan.FromDays(1)) return;
                token.ThrowIfCancellationRequested();
                // Keep the bytes recoverable until the index transaction commits.
                string staged = LibraryRoot.BackupFile(root, Guid.NewGuid().ToString("N") + Path.GetExtension(file));
                db.Run("DELETE FROM OldImages WHERE Backup=?", row.Leaf);
                File.Move(file, staged);
                try
                {
                    LibraryRoot.RejectLink(staged);
                    VerifyBytes(staged, image.Checksum);
                    db.Run("COMMIT");
                    committed = true;
                }
                catch { File.Move(staged, file); throw; }
                try { File.Delete(staged); }
                catch (Exception ex) { errors.Add("未清除暂存文件 " + staged + " · " + ex.Message); return; }
                removed++;
            }
            finally { if (!committed) db.Run("ROLLBACK"); }
        }

        try
        {
            foreach (var row in rows)
            {
                token.ThrowIfCancellationRequested();
                try { FileRetry.Run(() => Inspect(row), plan.Retries, token, retry); }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException or ArgumentException or NotSupportedException or FormatException or InvalidDataException)
                {
                    errors.Add(row.Leaf + " · " + ex.Message);
                    db.Run("DELETE FROM RecycleWarnings WHERE Backup=?", row.Leaf);
                }
            }
            if (pending.Count > 0)
            {
                db.Run("BEGIN IMMEDIATE");
                CheckPlan();
                string group = Guid.NewGuid().ToString("N");
                var now = Now();
                foreach (var (row, snapshot) in pending)
                {
                    token.ThrowIfCancellationRequested();
                    if (!Exists(row) || db.Run("SELECT 1 FROM RecycleWarnings WHERE Backup=? AND Snapshot=?",
                        row.Leaf, snapshot) != null) continue;
                    db.Run("INSERT OR REPLACE INTO RecycleWarnings VALUES(?,?,?,?)", row.Leaf, snapshot, group, Stamp(now));
                    warned++;
                }
                var notice = new Notice(group, now, "回收站到期预告",
                    $"{warned} 个备份最早于 {now.AddDays(1).ToLocalTime():yyyy-MM-dd HH:mm:ss} 永久清除，请及时恢复。",
                    "recycle", group, "", true, true);
                if (warned > 0) InsertNotice(db, notice);
                db.Run("COMMIT");
                if (warned > 0) NoticePosted?.Invoke(notice);
            }
        }
        catch (OperationCanceledException) { return new("已取消", $"已清除 {removed} 项，剩余项目未处理", removed); }
        string summary = $"预告 {warned} 项，清除 {removed} 项，引用保护 {kept} 项，异常 {errors.Count} 项";
        return new(errors.Count == 0 ? "成功" : removed + warned > 0 ? "部分失败" : "失败",
            string.Join("\n", errors.Take(8).Prepend(summary)), removed);
    }
}
