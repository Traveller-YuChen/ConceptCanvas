using System.IO;
using System.Runtime.InteropServices;

namespace ConceptCanvas.ResourceManagement;

// One short-lived connection per operation. All bound text is copied by SQLite.
internal sealed class Sqlite : IDisposable
{
    private const string Library = "winsqlite3.dll";
    [DllImport(Library, CharSet = CharSet.Unicode, ExactSpelling = true)]
    private static extern int sqlite3_open16(string path, out IntPtr database);
    [DllImport(Library)] private static extern int sqlite3_close(IntPtr db);
    [DllImport(Library)] private static extern int sqlite3_busy_timeout(IntPtr db, int milliseconds);
    [DllImport(Library)] private static extern IntPtr sqlite3_errmsg16(IntPtr db);
    [DllImport(Library, CharSet = CharSet.Unicode, ExactSpelling = true)]
    private static extern int sqlite3_prepare16_v2(IntPtr db, string sql, int bytes, out IntPtr statement, IntPtr tail);
    [DllImport(Library, CharSet = CharSet.Unicode, ExactSpelling = true)]
    private static extern int sqlite3_bind_text16(IntPtr statement, int position, string text, int bytes, IntPtr copy);
    [DllImport(Library)] private static extern int sqlite3_step(IntPtr statement);
    [DllImport(Library)] private static extern IntPtr sqlite3_column_text16(IntPtr statement, int index);
    [DllImport(Library)] private static extern int sqlite3_finalize(IntPtr statement);

    private IntPtr _db;

    internal Sqlite(string path)
    {
        try
        {
            Check(sqlite3_open16(path, out _db));
            Check(sqlite3_busy_timeout(_db, 1500));
        }
        catch { Dispose(); throw; }
    }

    internal string? Run(string sql, params string[] values)
    {
        Check(sqlite3_prepare16_v2(_db, sql, -1, out var statement, IntPtr.Zero));
        try
        {
            for (int i = 0; i < values.Length; i++)
                Check(sqlite3_bind_text16(statement, i + 1, values[i], -1, new IntPtr(-1)));
            int code = sqlite3_step(statement);
            if (code == 100) return Marshal.PtrToStringUni(sqlite3_column_text16(statement, 0));
            if (code != 101) Check(code);
            return null;
        }
        finally { sqlite3_finalize(statement); }
    }

    internal void Query(string sql, Action<Func<int, string>> read, params string[] values)
    {
        Check(sqlite3_prepare16_v2(_db, sql, -1, out var statement, IntPtr.Zero));
        try
        {
            for (int i = 0; i < values.Length; i++)
                Check(sqlite3_bind_text16(statement, i + 1, values[i], -1, new IntPtr(-1)));
            int code;
            while ((code = sqlite3_step(statement)) == 100)
                read(index => Marshal.PtrToStringUni(sqlite3_column_text16(statement, index)) ?? "");
            if (code != 101) Check(code);
        }
        finally { sqlite3_finalize(statement); }
    }

    private void Check(int code)
    {
        if (code != 0) throw new IOException(_db == IntPtr.Zero ? "无法打开资源索引。" :
            "资源索引：" + Marshal.PtrToStringUni(sqlite3_errmsg16(_db)));
    }

    public void Dispose()
    {
        if (_db != IntPtr.Zero) sqlite3_close(_db);
        _db = IntPtr.Zero;
    }
}
