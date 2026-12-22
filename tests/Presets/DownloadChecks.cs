using System.Text.Json;
using NexusDock.Models;
using System.Runtime.InteropServices;
using NexusDock.Services;

internal static class DownloadChecks
{
    [DllImport("winsqlite3.dll", CallingConvention = CallingConvention.Cdecl)]
    private static extern int sqlite3_open([MarshalAs(UnmanagedType.LPUTF8Str)] string file, out IntPtr db);
    [DllImport("winsqlite3.dll", CallingConvention = CallingConvention.Cdecl)]
    private static extern int sqlite3_exec(IntPtr db, string sql, IntPtr callback, IntPtr arg, IntPtr error);
    [DllImport("winsqlite3.dll", CallingConvention = CallingConvention.Cdecl)]
    private static extern int sqlite3_close(IntPtr db);
    internal static void Run()
    {
        static void Check(bool condition) { if (!condition) throw new Exception("Download progress assertion failed"); }
        var folder = Directory.CreateTempSubdirectory("SpectraDock-test-");
        try
        {
            var partial = Path.Combine(folder.FullName, "Unconfirmed 357571.crdownload");
            var final = Path.Combine(folder.FullName, "finished.bin");
            Check(DownloadProgress.Length(partial) == null && !File.Exists(partial));
            File.WriteAllBytes(partial, new byte[128]);
            using (var exclusive = File.Open(partial, FileMode.Open, FileAccess.Write, FileShare.None))
                Check(DownloadProgress.Length(partial) == 128);
            using var stop = new CancellationTokenSource();
            using var ready = new ManualResetEventSlim();
            var reader = Task.Run(() =>
            {
                do
                {
                    _ = DownloadProgress.Length(partial);
                    ready.Set();
                } while (!stop.IsCancellationRequested);
            });
            try
            {
                Check(ready.Wait(TimeSpan.FromSeconds(5)));
                for (int i = 0; i < 20; i++)
                {
                    File.Move(partial, final);
                    Check(DownloadProgress.Length(partial) == null);
                    File.Move(final, partial);
                }
                File.Move(partial, final);
            }
            finally { stop.Cancel(); reader.GetAwaiter().GetResult(); }
            Check(!File.Exists(partial) && DownloadProgress.Length(final) == 128);
            Console.WriteLine("Exclusive writer and concurrent partial download rename checks passed.");
        }
        finally { folder.Delete(true); }
        var a = new DownloadProgress();
        var b = new DownloadProgress();
        Check(a.Sample(100, TimeSpan.Zero).BytesPerSecond == null);
        Check(b.Sample(0, TimeSpan.Zero).Percent == null);
        var first = a.Sample(500, TimeSpan.FromSeconds(2), 1000);
        Check(first.Percent == 50 && first.BytesPerSecond == 200);
        Check(b.Sample(777, TimeSpan.FromSeconds(1)).BytesPerSecond == 777);
        Check(a.Sample(500, TimeSpan.FromSeconds(3)).BytesPerSecond == 0);
        Check(a.Sample(20, TimeSpan.FromSeconds(4), 10).Percent == null);
        Check(a.Sample(40, TimeSpan.FromSeconds(15)).BytesPerSecond == null);
        Check(a.Sample(100, TimeSpan.FromSeconds(16), 100).Percent == 100);
        Check(Settings.CreateDefault().UseBrowserDownloadSizes);
        Check(JsonSerializer.Deserialize<Settings>("{}")!.UseBrowserDownloadSizes);
        var disabled = Settings.CreateDefault();
        disabled.UseBrowserDownloadSizes = false;
        Check(!JsonSerializer.Deserialize<Settings>(JsonSerializer.Serialize(disabled))!.UseBrowserDownloadSizes);
        Console.WriteLine("Browser percentage default, legacy profile and saved opt-out checks passed.");
        if (OperatingSystem.IsWindows())
        {
            string file = Path.GetTempFileName();
            try
            {
                Check(sqlite3_open(file, out var db) == 0);
                try
                {
                    Check(sqlite3_exec(db, "CREATE TABLE downloads(id INTEGER PRIMARY KEY,current_path TEXT,total_bytes INTEGER,state INTEGER); INSERT INTO downloads VALUES(1,'a.crdownload',500,0),(2,'b.part',10,1),(3,'c.tmp',999,0);", IntPtr.Zero, IntPtr.Zero, IntPtr.Zero) == 0);
                }
                finally { sqlite3_close(db); }
                var totals = BrowserDownloadSizes.Read(new[] { "A.crdownload", "b.part" }, new[] { file });
                Check(totals.Count == 1 && totals["a.crdownload"] == 500);
            }
            finally { File.Delete(file); }
        }
        Console.WriteLine("Concurrent download speeds, percentages, stalls, resets and browser size checks passed.");
    }
}
