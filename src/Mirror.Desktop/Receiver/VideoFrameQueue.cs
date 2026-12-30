using System.Diagnostics.CodeAnalysis;
using System.Threading.Channels;

namespace Mirror.Probe;

/// <summary>デコード待ちの圧縮映像を件数とバイト数の両方で制限する。</summary>
internal sealed class VideoFrameQueue
{
    internal const int MaxFrames = 90;
    internal const int MaxBytes = 32 * 1024 * 1024;

    private readonly object _gate = new();
    private readonly Channel<LiveVideoSample> _frames = Channel.CreateBounded<LiveVideoSample>(MaxFrames);
    private int _bytes;
    private bool _waitForIdr = true;
    private bool _closed;

    internal int QueuedBytes
    {
        get { lock (_gate) return _bytes; }
    }

    // 同じ設定配列を参照する場合も各フレームに計上し、過小評価を避ける。
    private static long Size(LiveVideoSample sample) =>
        sample.AnnexB.LongLength + sample.CodecConfiguration.LongLength;

    /// <summary>受信側を待たせず、今回破棄したフレーム数を返す。</summary>
    internal int Offer(LiveVideoSample sample)
    {
        lock (_gate)
        {
            if (_closed || (_waitForIdr && !sample.KeyFrame)) return 1;

            long size = Size(sample);
            int dropped = 0;
            if (size > MaxBytes - _bytes || _frames.Reader.Count >= MaxFrames)
            {
                dropped = Drain();
                _waitForIdr = true;
                if (!sample.KeyFrame || size > MaxBytes) return dropped + 1;
            }

            if (_waitForIdr) sample = sample with { Discontinuous = true };
            if (!_frames.Writer.TryWrite(sample))
            {
                _waitForIdr = true;
                return dropped + 1;
            }
            _bytes += (int)size;
            _waitForIdr = false;
            return dropped;
        }
    }

    internal ValueTask<bool> WaitToReadAsync(CancellationToken token) =>
        _frames.Reader.WaitToReadAsync(token);

    internal bool TryRead([NotNullWhen(true)] out LiveVideoSample? sample)
    {
        lock (_gate)
        {
            if (!_frames.Reader.TryRead(out sample)) return false;
            _bytes -= (int)Size(sample);
            return true;
        }
    }

    internal int Complete()
    {
        lock (_gate)
        {
            _closed = true;
            _frames.Writer.TryComplete();
            return Drain();
        }
    }

    private int Drain()
    {
        int count = 0;
        while (_frames.Reader.TryRead(out _)) count++;
        _bytes = 0;
        return count;
    }
}
