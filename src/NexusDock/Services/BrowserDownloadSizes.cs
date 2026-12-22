using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;

namespace NexusDock.Services;

// Local size lookup while Downloads is open. No database copies, URL queries, writes, background indexing or persisted paths.
internal static class BrowserDownloadSizes
{
    private const string Lib = "winsqlite3.dll";
    [DllImport(Lib, CallingConvention = CallingConvention.Cdecl)]
    private static extern int sqlite3_open_v2([MarshalAs(UnmanagedType.LPUTF8Str)] string path, out IntPtr db, int flags, IntPtr vfs);
    [DllImport(Lib, CallingConvention = CallingConvention.Cdecl)]
    private static extern int sqlite3_prepare_v2(IntPtr db, [MarshalAs(UnmanagedType.LPUTF8Str)] string sql, int length, out IntPtr stmt, IntPtr tail);
    [DllImport(Lib, CallingConvention = CallingConvention.Cdecl)]
    private static extern int sqlite3_step(IntPtr stmt);
    [DllImport(Lib, CallingConvention = CallingConvention.Cdecl)]
    private static extern IntPtr sqlite3_column_text(IntPtr stmt, int index);
    [DllImport(Lib, CallingConvention = CallingConvention.Cdecl)]
    private static extern long sqlite3_column_int64(IntPtr stmt, int index);
    [DllImport(Lib, CallingConvention = CallingConvention.Cdecl)]
    private static extern int sqlite3_finalize(IntPtr stmt);
    [DllImport(Lib, CallingConvention = CallingConvention.Cdecl)]
    private static extern int sqlite3_close(IntPtr db);

    private static IEnumerable<string> Candidates()
    {
        string roaming = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
        string local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        foreach (var root in new[] {
            Path.Combine(roaming, "Opera Software", "Opera GX Stable"),
            Path.Combine(roaming, "Opera Software", "Opera Stable"),
            Path.Combine(local, "Google", "Chrome", "User Data"),
            Path.Combine(local, "Microsoft", "Edge", "User Data") })
        {
            if (!Directory.Exists(root)) continue;
            yield return Path.Combine(root, "History");
            yield return Path.Combine(root, "Default", "History");
            foreach (var dir in Directory.EnumerateDirectories(root, "Profile *").Take(16))
                yield return Path.Combine(dir, "History");
        }
    }

    internal static Dictionary<string, long> Read(string[] files, IEnumerable<string> profiles = null)
    {
        var result = new Dictionary<string, long>(StringComparer.OrdinalIgnoreCase);
        var active = new HashSet<string>(files, StringComparer.OrdinalIgnoreCase);
        if (active.Count == 0) return result;
        try
        {
            foreach (string path in profiles ?? Candidates())
            {
                if (!File.Exists(path) || (File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0) continue;
                IntPtr db = IntPtr.Zero, stmt = IntPtr.Zero;
                try
                {
                    if (sqlite3_open_v2(path, out db, 1 /* SQLITE_OPEN_READONLY */, IntPtr.Zero) != 0) continue;
                    const string query = "SELECT current_path, total_bytes FROM downloads WHERE state=0 AND total_bytes>0 ORDER BY id DESC LIMIT 128";
                    if (sqlite3_prepare_v2(db, query, -1, out stmt, IntPtr.Zero) != 0) continue;
                    while (sqlite3_step(stmt) == 100)
                    {
                        var file = Marshal.PtrToStringUTF8(sqlite3_column_text(stmt, 0));
                        if (file != null && active.Contains(file)) result.TryAdd(file, sqlite3_column_int64(stmt, 1));
                    }
                }
                finally
                {
                    if (stmt != IntPtr.Zero) sqlite3_finalize(stmt);
                    if (db != IntPtr.Zero) sqlite3_close(db);
                }
                if (result.Count == active.Count) break;
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or DllNotFoundException or EntryPointNotFoundException) { }
        return result;
    }
}
