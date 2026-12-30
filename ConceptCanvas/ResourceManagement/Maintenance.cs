using System.IO;

namespace ConceptCanvas.ResourceManagement;

internal static class FileRetry
{
    internal static void Run(Action action, int retries, CancellationToken token, Action? retry = null)
    {
        for (int attempt = 0; ; attempt++)
        {
            token.ThrowIfCancellationRequested();
            try { action(); return; }
            catch (IOException ex) when (attempt < retries && (ex.HResult & 0xffff) is 32 or 33)
            {
                retry?.Invoke();
                token.WaitHandle.WaitOne(200 * (attempt + 1));
            }
        }
    }
}

internal enum Job { Uncheck, Ignored, Imports, Decisions, Logs, Scan, Audit, Recycle }

internal sealed record JobPlan(Job Id, string Name, bool Enabled, int Period, int Retention = 0,
    int Retries = 1, int Threshold = 0)
{
    internal static readonly JobPlan[] Defaults =
    [
        new(Job.Uncheck, "Uncheck 批次整理", true, 1, Threshold: 50),
        new(Job.Ignored, "忽略记录清理", true, 1, 180),
        new(Job.Imports, "导入历史清理", false, 1, 180),
        new(Job.Decisions, "已处理记录精简", false, 1, 90),
        new(Job.Logs, "任务日志清理", true, 1, 30),
        new(Job.Scan, "全局重复扫描", false, 7),
        new(Job.Audit, "文件与索引检查", false, 7),
        new(Job.Recycle, "回收站到期清理", false, 1, 30)
    ];
    internal static JobPlan Default(Job id) => Defaults.Single(p => p.Id == id);
    public override string ToString() => Name;
}

internal sealed record JobState(JobPlan Plan, DateTime? Last, DateTime? Success, string Summary)
{
    internal DateTime? Next => !Plan.Enabled ? null : Last?.Date.AddDays(Plan.Period) ?? DateTime.MinValue;
    internal bool Due(DateTime now) => Next is DateTime next && now >= next;
}

internal sealed record JobResult(string State, string Detail, int Count = 0,
    ResourceStore.OrganizeResult? Organized = null, ImportBatch? Batch = null, List<ResourceStore.BinItem>? Rows = null);

internal sealed partial class ResourceManager
{
    private readonly Dictionary<Job,CancellationTokenSource> _jobs = [];
    private bool _stopping;
    internal event Action? JobsChanged;
    internal bool Active(Job id) { lock (_jobs) return _jobs.ContainsKey(id); }
    internal void Cancel(Job id) { lock (_jobs) if (_jobs.TryGetValue(id, out var stop)) stop.Cancel(); }
    internal void StopMaintenance()
    {
        lock (_jobs)
        {
            _stopping = true;
            foreach (var stop in _jobs.Values) stop.Cancel();
        }
    }

    internal Task CheckScheduleAsync(DateTime now) => Task.Run(() =>
    {
        if (!File.Exists(Path.Combine(Root, "resources.db"))) return;
        foreach (var plan in JobPlan.Defaults)
        {
            lock (_jobs) if (_stopping) return;
            try
            {
                if (Store.Schedule(plan.Id).Due(now))
                    RunJob(plan.Id, "计划", CancellationToken.None, now);
            }
            catch (Exception ex) { System.Diagnostics.Trace.TraceError(ex.ToString()); }
        }
    });

    internal Task<JobResult> RunJobAsync(Job id, CancellationToken token = default, Action<string>? progress = null) =>
        Task.Run(() => RunJob(id, "手动", token, DateTime.Now, progress));

    private JobResult RunJob(Job id, string source, CancellationToken token, DateTime now, Action<string>? progress = null)
    {
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(token);
        lock (_jobs)
        {
            if (_stopping) return new("已取消", "应用正在退出");
            if (!_jobs.TryAdd(id, stop)) return new("已跳过", "同一任务已在运行或等待。");
        }
        try
        {
            JobsChanged?.Invoke();
            // Foreground import can request a threshold run while it owns this reentrant lock.
            while (!Monitor.TryEnter(_importGate, 100))
            {
                if (!stop.IsCancellationRequested) continue;
                var cancelled = new JobResult("已取消", "等待资源库时取消");
                Store.FinishJob(id, source, now, DateTime.Now, now, 0, cancelled);
                return cancelled;
            }
            try
            {
                var schedule = Store.Schedule(id);
                var plan = schedule.Plan;
                if (source == "计划" && !schedule.Due(now) || source == "数量" && !plan.Enabled)
                    return new("已跳过", "计划已变化或未到期");
                if (source == "数量" && !Store.ReachedThreshold(plan.Threshold))
                    return new("已跳过", "未达到数量阈值");
                var start = DateTime.Now;
                JobResult result;
                int retries = 0, fileRetries = 0;
                while (true)
                {
                    try
                    {
                        stop.Token.ThrowIfCancellationRequested();
                        result = Execute(plan, source, now, stop.Token, progress, () => fileRetries++);
                        break;
                    }
                    catch (OperationCanceledException) { result = new("已取消", "已停止执行"); break; }
                    catch (IOException) when (retries < plan.Retries && id is not (Job.Scan or Job.Recycle))
                    {
                        retries++;
                        stop.Token.WaitHandle.WaitOne(250 * retries);
                    }
                    catch (Exception ex) { result = new("失败", ex.Message); break; }
                }
                Store.FinishJob(id, source, start, DateTime.Now, now, retries + fileRetries, result);
                return result;
            }
            finally { Monitor.Exit(_importGate); }
        }
        finally
        {
            lock (_jobs) _jobs.Remove(id);
            JobsChanged?.Invoke();
        }
    }

    private JobResult Execute(JobPlan plan, string source, DateTime now, CancellationToken token, Action<string>? progress, Action retry)
    {
        string State(int count, int errors) => token.IsCancellationRequested ? "已取消" :
            errors == 0 ? "成功" : count > 0 ? "部分失败" : "失败";
        switch (plan.Id)
        {
            case Job.Uncheck:
                var organized = Store.Organize(now, source, token, plan.Threshold, plan.Retries, retry);
                if (organized.Moved > 0) ImagesChanged?.Invoke();
                return new(State(organized.Moved, organized.Errors.Count),
                    string.Join("\n", organized.Errors.Take(8).Prepend(organized.Summary)), organized.Moved, Organized: organized);
            case Job.Scan:
                var batch = Scan(null, "images", token, progress, source, plan.Retries, retry);
                int count = batch.Items.Count(i => i.Result == "已检查");
                return new(State(count, batch.Items.Count(i => i.Result == "失败")), batch.Summary, count, Batch: batch);
            case Job.Recycle:
                return Store.ExpireBackups(plan, TimeProvider.System, token, retry);
            case Job.Audit:
                var rows = Store.BinItems(true, token, plan.Retries, retry);
                var problems = rows.Where(r => r.Problem != "").ToArray();
                return new("成功", string.Join("\n", problems.Take(5).Select(r => r.Title + " · " + r.Problem)
                    .Prepend($"发现 {problems.Length} 项异常，可在回收站复查。")), problems.Length, Rows: rows);
            default:
                int changed = Store.Clean(plan, now, token);
                return new("成功", $"处理 {changed} 条记录", changed);
        }
    }
}
