using System.IO;
using System.Security.Cryptography;
using System.Text.Json;

namespace ConceptCanvas.ResourceManagement;

internal sealed partial class ResourceStore
{
    private static void EnsureDecisions(Sqlite db) => db.Run("""
        CREATE TABLE IF NOT EXISTS DuplicateDecisions(
            Batch TEXT, Hash TEXT, State TEXT, Members TEXT, Created TEXT, PRIMARY KEY(Batch,Hash))
        """);

    private static void RemoveExpired(Sqlite db, DateTime utcNow)
    {
        EnsureJobs(db);
        var plan = Plan(db, Job.Ignored);
        if (!plan.Enabled) return;
        db.Run("DELETE FROM DuplicateDecisions WHERE State='已忽略' AND Created<=?",
            utcNow.AddDays(-plan.Retention).ToString("O"));
    }

    internal record IgnoredEntry(string Batch, string Hash, string Created, string Source, string[] Members)
    {
        internal DateTime Start => DateTime.ParseExact(Created, "O", System.Globalization.CultureInfo.InvariantCulture,
            System.Globalization.DateTimeStyles.RoundtripKind);
    }

    internal List<IgnoredEntry> IgnoredEntries(DateTime? utcNow = null)
    {
        using var db = Open();
        EnsureDecisions(db);
        RemoveExpired(db, utcNow ?? DateTime.UtcNow);
        List<IgnoredEntry> entries = [];
        Dictionary<string,string> names = [];
        string Describe(string id)
        {
            if (!names.TryGetValue(id, out string? name))
                names[id] = name = db.Run("SELECT Path FROM Resources WHERE Kind='Image' AND Id=?", ResolveId(db, id)) ?? "索引中已不存在";
            return name + "  ·  " + id;
        }
        db.Query("""
            SELECT d.Batch,d.Hash,d.Created,b.Target,d.Members FROM DuplicateDecisions d
            LEFT JOIN ImportBatches b ON b.Id=d.Batch WHERE d.State='已忽略'
            ORDER BY d.Created DESC,d.rowid DESC
            """, c => entries.Add(new(c(0), c(1), c(2), c(3),
                JsonSerializer.Deserialize<string[]>(c(4))!.Select(Describe).ToArray())));
        return entries;
    }

    internal void RestoreIgnored(IEnumerable<IgnoredEntry> entries)
    {
        using var db = Open();
        db.Run("BEGIN IMMEDIATE");
        foreach (var entry in entries)
        {
            db.Run("DELETE FROM DuplicateDecisions WHERE Batch=? AND Hash=? AND State='已忽略' AND Created=?",
                entry.Batch, entry.Hash, entry.Created);
            if (db.Run("SELECT changes()") != "1")
                throw new IOException("记录已更新，请刷新后重新选择。");
        }
        db.Run("COMMIT");
    }

    internal Dictionary<string,string> Decisions(string batch)
    {
        using var db = Open();
        EnsureDecisions(db);
        RemoveExpired(db, DateTime.UtcNow);
        Dictionary<string,string> result = [];
        db.Query("SELECT Hash,State FROM DuplicateDecisions WHERE Batch=?", c => result.Add(c(0), c(1)), batch);
        return result;
    }

    internal Dictionary<string,List<HashSet<string>>> IgnoredGroups()
    {
        using var db = Open();
        EnsureDecisions(db);
        RemoveExpired(db, DateTime.UtcNow);
        Dictionary<string,List<HashSet<string>>> groups = [];
        db.Query("SELECT Hash,Members FROM DuplicateDecisions WHERE State='已忽略' ORDER BY Created DESC", c =>
        {
            if (!groups.TryGetValue(c(0), out var list)) groups[c(0)] = list = [];
            list.Add(JsonSerializer.Deserialize<HashSet<string>>(c(1))!);
        });
        return groups;
    }

    internal void DecideGroups(string batch, string[] hashes, string state)
    {
        if (state is not ("已处理" or "已忽略" or "待处理")) throw new ArgumentException(nameof(state));
        using var db = Open();
        EnsureDecisions(db);
        db.Run("BEGIN IMMEDIATE");
        var matches = ReadItems(db, batch).Where(i => i.Match != "").ToLookup(i => i.Hash);
        foreach (string hash in hashes.Distinct())
        {
            if (!matches.Contains(hash)) throw new IOException("批次记录已变化，请刷新。");
            if (db.Run("SELECT State FROM DuplicateDecisions WHERE Batch=? AND Hash=?", batch, hash) == "已合并")
                throw new IOException("已合并的组不能重新标记，请排除该组。");
            if (state == "待处理")
            {
                db.Run("DELETE FROM DuplicateDecisions WHERE Batch=? AND Hash=?", batch, hash);
                continue;
            }
            var ids = matches[hash].SelectMany(i => new[] { i.Resource, i.Match }).Where(id => id != "").Distinct().ToArray();
            if (state == "已忽略" && ids.Length < 2)
                throw new IOException("该组只有一个库内资源，无法忽略。可选择保留全部。");
            foreach (string id in ids)
            {
                string? path = db.Run("SELECT Path FROM Resources WHERE Kind='Image' AND Id=? AND Checksum=?", id, hash);
                if (path == null) throw new IOException("资源索引已变化，请重新扫描。");
                using var file = File.OpenRead(LibraryRoot.ImageFile(root, path));
                if (Convert.ToHexString(SHA256.HashData(file)) != hash)
                    throw new IOException("资源内容已变化，请重新扫描。");
            }
            db.Run("INSERT OR REPLACE INTO DuplicateDecisions VALUES(?,?,?,?,?)", batch, hash, state,
                JsonSerializer.Serialize(ids), DateTime.UtcNow.ToString("O"));
        }
        db.Run("COMMIT");
    }
}
