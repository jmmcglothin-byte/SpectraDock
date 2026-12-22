using System;
using System.Collections.Generic;
using System.IO;

namespace NexusDock.Services;

internal readonly record struct TransferReading(long Bytes, long? BytesPerSecond, long? Total)
{
    internal double? Percent => Total is > 0 && Bytes <= Total.Value ? 100d * Bytes / Total.Value : null;
}

// Each row owns its own monotonic sampling window. Do not count bytes already
// on disk when opening the shelf, or across a file truncation/restart.
internal sealed class DownloadProgress
{
    private readonly Queue<(TimeSpan Time, long Bytes)> _samples = new();
    private long _last;
    private TimeSpan _time;
    internal TransferReading Sample(long bytes, TimeSpan now, long? total = null)
    {
        if (bytes < _last || now <= _time || now - _time > TimeSpan.FromSeconds(5)) _samples.Clear();
        if (bytes == _last && _samples.Count > 0) _samples.Clear();
        _samples.Enqueue((now, bytes));
        while (_samples.Count > 3) _samples.Dequeue();
        var first = _samples.Peek();
        long? rate = first.Time < now ? (long)Math.Round((bytes - first.Bytes) / (now - first.Time).TotalSeconds) :
            bytes == _last && now > _time && now - _time <= TimeSpan.FromSeconds(5) && _hasSample ? 0L : null;
        _hasSample = true;
        _last = bytes;
        _time = now;
        return new(bytes, rate, total is > 0 && total >= bytes ? total : null);
    }
    private bool _hasSample;

    internal static long? Length(string path)
    {
        // Query metadata only. The browser owns the data stream and final rename.
        // A fresh FileInfo avoids carrying cached lengths across samples.
        try { return new FileInfo(path).Length; }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or NotSupportedException or ArgumentException)
        {
            return null;
        }
    }
}
