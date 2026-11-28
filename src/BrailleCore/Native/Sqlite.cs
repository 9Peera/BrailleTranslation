using System.Runtime.InteropServices;
using System.Text;

namespace ThaiBraille.Core.Native;

/// <summary>
/// Minimal SQLite access via P/Invoke: winsqlite3.dll (built into Windows 10+) or libsqlite3.
/// Only what the correction store needs: open, exec, prepared statements with text/int64.
/// </summary>
public sealed unsafe class SqliteDb : IDisposable
{
    private const int SQLITE_OK = 0, SQLITE_ROW = 100, SQLITE_DONE = 101;
    private const int OPEN_READWRITE = 0x02, OPEN_CREATE = 0x04, OPEN_FULLMUTEX = 0x10000;
    private static readonly IntPtr Transient = new(-1);
    private static IntPtr _lib;
    private static delegate* unmanaged[Cdecl]<byte*, IntPtr*, int, byte*, int> _open;
    private static delegate* unmanaged[Cdecl]<IntPtr, int> _closeDb;
    private static delegate* unmanaged[Cdecl]<IntPtr, byte*, int, IntPtr*, byte**, int> _prepare;
    private static delegate* unmanaged[Cdecl]<IntPtr, int, byte*, int, IntPtr, int> _bindText;
    private static delegate* unmanaged[Cdecl]<IntPtr, int, long, int> _bindInt64;
    private static delegate* unmanaged[Cdecl]<IntPtr, int, int> _bindNull;
    private static delegate* unmanaged[Cdecl]<IntPtr, int> _step;
    private static delegate* unmanaged[Cdecl]<IntPtr, int, byte*> _colText;
    private static delegate* unmanaged[Cdecl]<IntPtr, int, int> _colBytes;
    private static delegate* unmanaged[Cdecl]<IntPtr, int, long> _colInt64;
    private static delegate* unmanaged[Cdecl]<IntPtr, int> _finalize;
    private static delegate* unmanaged[Cdecl]<IntPtr, byte*> _errmsg;
    private static delegate* unmanaged[Cdecl]<IntPtr, long> _lastRowId;
    private static readonly object InitGate = new();

    private IntPtr _db;
    private readonly object _gate = new();

    private static void Ensure()
    {
        lock (InitGate)
        {
            if (_lib != IntPtr.Zero) return;
            _lib = NativeLoader.Load("SQLite",
                NativeLoader.PlatformNames("winsqlite3.dll", new[] { "libsqlite3.so.0", "libsqlite3.so" }, "libsqlite3.dylib"),
                "TBS_SQLITE");
            _open = (delegate* unmanaged[Cdecl]<byte*, IntPtr*, int, byte*, int>)NativeLoader.Export(_lib, "sqlite3_open_v2");
            _closeDb = (delegate* unmanaged[Cdecl]<IntPtr, int>)NativeLoader.Export(_lib, "sqlite3_close_v2");
            _prepare = (delegate* unmanaged[Cdecl]<IntPtr, byte*, int, IntPtr*, byte**, int>)NativeLoader.Export(_lib, "sqlite3_prepare_v2");
            _bindText = (delegate* unmanaged[Cdecl]<IntPtr, int, byte*, int, IntPtr, int>)NativeLoader.Export(_lib, "sqlite3_bind_text");
            _bindInt64 = (delegate* unmanaged[Cdecl]<IntPtr, int, long, int>)NativeLoader.Export(_lib, "sqlite3_bind_int64");
            _bindNull = (delegate* unmanaged[Cdecl]<IntPtr, int, int>)NativeLoader.Export(_lib, "sqlite3_bind_null");
            _step = (delegate* unmanaged[Cdecl]<IntPtr, int>)NativeLoader.Export(_lib, "sqlite3_step");
            _colText = (delegate* unmanaged[Cdecl]<IntPtr, int, byte*>)NativeLoader.Export(_lib, "sqlite3_column_text");
            _colBytes = (delegate* unmanaged[Cdecl]<IntPtr, int, int>)NativeLoader.Export(_lib, "sqlite3_column_bytes");
            _colInt64 = (delegate* unmanaged[Cdecl]<IntPtr, int, long>)NativeLoader.Export(_lib, "sqlite3_column_int64");
            _finalize = (delegate* unmanaged[Cdecl]<IntPtr, int>)NativeLoader.Export(_lib, "sqlite3_finalize");
            _errmsg = (delegate* unmanaged[Cdecl]<IntPtr, byte*>)NativeLoader.Export(_lib, "sqlite3_errmsg");
            _lastRowId = (delegate* unmanaged[Cdecl]<IntPtr, long>)NativeLoader.Export(_lib, "sqlite3_last_insert_rowid");
        }
    }

    public SqliteDb(string path)
    {
        Ensure();
        var dir = Path.GetDirectoryName(Path.GetFullPath(path));
        if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
        var p = Encoding.UTF8.GetBytes(path + "\0");
        IntPtr db;
        int rc;
        fixed (byte* pp = p) rc = _open(pp, &db, OPEN_READWRITE | OPEN_CREATE | OPEN_FULLMUTEX, null);
        if (rc != SQLITE_OK) throw new IOException($"Cannot open SQLite database '{path}' (code {rc}).");
        _db = db;
        Execute("PRAGMA journal_mode=WAL;");
        Execute("PRAGMA foreign_keys=ON;");
    }

    private string Error() => Marshal.PtrToStringUTF8((IntPtr)_errmsg(_db)) ?? "unknown error";

    public void Execute(string sql, params object?[] args) => Query(sql, args, _ => { });

    public long Insert(string sql, params object?[] args)
    {
        lock (_gate) { Query(sql, args, _ => { }); return _lastRowId(_db); }
    }

    /// <summary>Runs a statement, calling onRow for each result row.</summary>
    public void Query(string sql, object?[] args, Action<Row> onRow)
    {
        lock (_gate)
        {
            var s = Encoding.UTF8.GetBytes(sql + "\0");
            IntPtr stmt;
            fixed (byte* sp = s)
                if (_prepare(_db, sp, -1, &stmt, null) != SQLITE_OK) throw new InvalidOperationException($"SQLite prepare failed: {Error()} | {sql}");
            try
            {
                for (int i = 0; i < args.Length; i++)
                {
                    int idx = i + 1, rc;
                    switch (args[i])
                    {
                        case null: rc = _bindNull(stmt, idx); break;
                        case long l: rc = _bindInt64(stmt, idx, l); break;
                        case int n: rc = _bindInt64(stmt, idx, n); break;
                        case bool b: rc = _bindInt64(stmt, idx, b ? 1 : 0); break;
                        default:
                            var bytes = Encoding.UTF8.GetBytes(Convert.ToString(args[i], System.Globalization.CultureInfo.InvariantCulture) ?? "");
                            fixed (byte* bp = bytes) rc = _bindText(stmt, idx, bp, bytes.Length, Transient);
                            break;
                    }
                    if (rc != SQLITE_OK) throw new InvalidOperationException($"SQLite bind failed: {Error()}");
                }
                while (true)
                {
                    int rc = _step(stmt);
                    if (rc == SQLITE_ROW) onRow(new Row(stmt));
                    else if (rc == SQLITE_DONE) break;
                    else throw new InvalidOperationException($"SQLite step failed: {Error()} | {sql}");
                }
            }
            finally { _finalize(stmt); }
        }
    }

    public readonly struct Row
    {
        private readonly IntPtr _stmt;
        internal Row(IntPtr stmt) => _stmt = stmt;
        public string? Text(int col)
        {
            var p = _colText(_stmt, col);
            if (p == null) return null;
            return Encoding.UTF8.GetString(p, _colBytes(_stmt, col));
        }
        public long Int64(int col) => _colInt64(_stmt, col);
    }

    public void Dispose()
    {
        lock (_gate)
        {
            if (_db != IntPtr.Zero) { _closeDb(_db); _db = IntPtr.Zero; }
        }
    }
}
