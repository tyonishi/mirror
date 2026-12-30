using System.Text;

namespace Mirror.Desktop;

/// <summary>呼び出し元で TextWriter.Synchronized を使用する。ログの障害で受信を止めない。</summary>
internal sealed class TimestampedLog : TextWriter
{
    internal const int MaxBytes = 1024 * 1024;
    internal const int LinesPerSecond = 32;
    private readonly FileStream _file;
    private readonly TimeProvider _clock;
    private readonly long _start;
    private long _second;
    private int _lines;
    private bool _failed;

    internal TimestampedLog(string path, TimeProvider? clock = null)
    {
        _file = new FileStream(path, FileMode.Create, FileAccess.Write, FileShare.Read);
        _clock = clock ?? TimeProvider.System;
        _start = _clock.GetTimestamp();
    }

    public override Encoding Encoding => Encoding.UTF8;

    public override void WriteLine(string? value)
    {
        if (_failed) return;
        var elapsed = _clock.GetElapsedTime(_start);
        long second = elapsed.Ticks / TimeSpan.TicksPerSecond;
        if (second != _second)
        {
            _second = second;
            _lines = 0;
        }
        if (_lines >= LinesPerSecond) return;
        _lines++;
        if (value?.Length > 512) value = value[..512];
        value = value?.Replace('\r', ' ').Replace('\n', ' ');
        var bytes = Encoding.GetBytes($"[{elapsed.TotalSeconds:F3}s] {value}{Environment.NewLine}");
        try
        {
            // 起動時と同じく単一ファイルだけを保持し、上限を超える前に先頭から書き直す。
            if (_file.Position + bytes.Length > MaxBytes)
            {
                _file.SetLength(0);
                _file.Position = 0;
            }
            _file.Write(bytes);
            _file.Flush();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            _failed = true;
        }
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing) _file.Dispose();
        base.Dispose(disposing);
    }
}
