using System.Globalization;
using System.IO;

namespace ConceptCanvas.ResourceManagement;

internal sealed partial class ResourceStore
{
    private static string Stamp(DateTime time) => time.ToString("O", CultureInfo.InvariantCulture);
    private static DateTime? Time(string value) => DateTime.TryParse(value, CultureInfo.InvariantCulture,
        DateTimeStyles.RoundtripKind, out var date) ? date : null;

    private static void EnsureJobs(Sqlite db)
    {
        db.Run("""
            CREATE TABLE IF NOT EXISTS JobPlans(Id TEXT PRIMARY KEY, Enabled INTEGER, Period INTEGER,
                Retention INTEGER, Retries INTEGER, Threshold INTEGER)
            """);
        db.Run("CREATE TABLE IF NOT EXISTS JobState(Id TEXT PRIMARY KEY, LastRun TEXT, Success TEXT, Summary TEXT)");
        db.Run("""
            CREATE TABLE IF NOT EXISTS JobHistory(Id TEXT, TriggerName TEXT, Started TEXT, Finished TEXT,
                State TEXT, Count INTEGER, Retries INTEGER, Detail TEXT)
            """);
    }

    private static JobPlan Plan(Sqlite db, Job id)
    {
        var plan = JobPlan.Default(id);
        db.Query("SELECT Enabled,Period,Retention,Retries,Threshold FROM JobPlans WHERE Id=?", c =>
            plan = plan with { Enabled = c(0) == "1", Period = int.Parse(c(1)), Retention = int.Parse(c(2)),
                Retries = int.Parse(c(3)), Threshold = int.Parse(c(4)) }, id.ToString());
        return plan;
    }

    internal JobState Schedule(Job id)
    {
        using var db = Open();
        EnsureJobs(db);
        var state = new JobState(Plan(db, id), null, null, "");
        db.Query("SELECT LastRun,Success,Summary FROM JobState WHERE Id=?", c =>
            state = state with { Last = Time(c(0)), Success = Time(c(1)), Summary = c(2) }, id.ToString());
        return state;
    }

    internal void Configure(JobPlan plan)
    {
        var defaults = JobPlan.Default(plan.Id);
        if (plan.Period is < 1 or > 365 || plan.Retries is < 0 or > 3 ||
            defaults.Retention > 0 && plan.Retention is < 1 or > 3650 ||
            plan.Id == Job.Uncheck && plan.Threshold is < 2 or > 10000)
            throw new ArgumentException("周期为 1–365 天，保留期为 1–3650 天，重试 0–3 次，批次阈值为 2–10000。");
        using var db = Open();
        EnsureJobs(db);
        db.Run("BEGIN IMMEDIATE");
        if (plan.Id == Job.Recycle && Plan(db, plan.Id) != plan)
        {
            EnsureWarnings(db);
            db.Run("DELETE FROM RecycleWarnings");
        }
        db.Run("INSERT OR REPLACE INTO JobPlans VALUES(?,?,?,?,?,?)", plan.Id.ToString(), plan.Enabled ? "1" : "0",
            plan.Period.ToString(), plan.Retention.ToString(), plan.Retries.ToString(), plan.Threshold.ToString());
        db.Run("COMMIT");
    }

    internal void FinishJob(Job id, string source, DateTime start, DateTime end, DateTime now, int retries, JobResult result)
    {
        using var db = Open();
        EnsureJobs(db);
        db.Run("BEGIN IMMEDIATE");
        string key = id.ToString();
        db.Run("INSERT INTO JobHistory VALUES(?,?,?,?,?,?,?,?)", key, source, Stamp(start), Stamp(end),
            result.State, result.Count.ToString(), retries.ToString(), result.Detail);
        db.Run("INSERT OR IGNORE INTO JobState VALUES(?,NULL,NULL,'')", key);
        db.Run("""
            UPDATE JobState SET LastRun=CASE WHEN ?='数量' THEN LastRun ELSE ? END,
                Success=CASE WHEN ?='成功' THEN ? ELSE Success END, Summary=? WHERE Id=?
            """, source, Stamp(now), result.State, Stamp(end), result.State + " · " + result.Detail.Split('\n')[0], key);
        db.Run("COMMIT");
        if (result.State is "失败" or "部分失败" || id == Job.Audit && result.Count > 0)
            Publish(JobPlan.Default(id).Name, result.State + " · " + result.Detail.Split('\n')[0],
                id == Job.Audit ? "audit" : "job", key, Stamp(start), true);
        else if (result.State == "成功" && result.Batch is { } batch && batch.Items.Any(i => i.Match != ""))
            Publish("全局重复扫描", batch.Summary, "duplicates", batch.Id, "", false);
    }

    internal List<string> JobHistory(Job id, string? started = null)
    {
        using var db = Open();
        EnsureJobs(db);
        List<string> rows = [];
        db.Query("""
            SELECT TriggerName,Started,Finished,State,Count,Retries,Detail FROM JobHistory
            WHERE Id=? AND (?='' OR Started=?) ORDER BY rowid DESC LIMIT 100
            """, c => rows.Add($"{Time(c(1)):yyyy-MM-dd HH:mm:ss} — {Time(c(2)):HH:mm:ss}  ·  {c(0)}  ·  {c(3)}  ·  {c(4)} 项  ·  重试 {c(5)} 次\n{c(6)}"), id.ToString(), started ?? "", started ?? "");
        return rows;
    }

    internal int Clean(JobPlan plan, DateTime now, CancellationToken token)
    {
        using var db = Open();
        db.Run("BEGIN IMMEDIATE");
        EnsureJobs(db);
        EnsureImports(db);
        EnsureDecisions(db);
        var cutoff = now.AddDays(-plan.Retention);
        int count;
        if (plan.Id == Job.Imports)
        {
            EnsureUncheck(db);
            List<string> batches = [];
            db.Query("""
                SELECT b.Id FROM ImportBatches b JOIN ImportSummaries s ON b.Id=s.Batch
                WHERE b.Created<? AND b.State IN ('完成','扫描完成')
                AND NOT EXISTS(SELECT 1 FROM OldImages WHERE Batch=b.Id)
                AND NOT EXISTS(SELECT 1 FROM UncheckItems WHERE Batch=b.Id)
                AND NOT EXISTS(SELECT 1 FROM DuplicateDecisions WHERE Batch=b.Id AND State='已忽略')
                """, c => batches.Add(c(0)), cutoff.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture));
            count = 0;
            foreach (string batch in batches)
            {
                token.ThrowIfCancellationRequested();
                var hashes = ReadItems(db, batch).Where(i => i.Match != "").Select(i => i.Hash).Distinct();
                if (hashes.Any(hash => db.Run("SELECT State FROM DuplicateDecisions WHERE Batch=? AND Hash=?",
                    batch, hash) is not ("已处理" or "已合并"))) continue;
                db.Run("DELETE FROM DuplicateDecisions WHERE Batch=?", batch);
                db.Run("DELETE FROM ImportItems WHERE Batch=?", batch);
                db.Run("DELETE FROM ImportSummaries WHERE Batch=?", batch);
                db.Run("DELETE FROM ImportBatches WHERE Id=?", batch);
                count++;
            }
        }
        else
        {
            switch (plan.Id)
            {
                case Job.Ignored:
                    db.Run("DELETE FROM DuplicateDecisions WHERE State='已忽略' AND Created<=?", Stamp(cutoff.ToUniversalTime()));
                    break;
                case Job.Decisions:
                    // Keep the status so cleanup never turns a resolved group into a pending one.
                    db.Run("UPDATE DuplicateDecisions SET Members='[]' WHERE State='已处理' AND Members<>'[]' AND Created<=?",
                        Stamp(cutoff.ToUniversalTime()));
                    break;
                case Job.Logs:
                    db.Run("DELETE FROM JobHistory WHERE Finished<=?", Stamp(cutoff));
                    break;
                default: throw new ArgumentException("未知清理任务。");
            }
            count = int.Parse(db.Run("SELECT changes()")!);
        }
        token.ThrowIfCancellationRequested();
        db.Run("COMMIT");
        return count;
    }
}
