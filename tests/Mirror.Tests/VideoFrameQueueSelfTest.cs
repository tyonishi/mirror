using Mirror.Probe;

internal static class VideoFrameQueueSelfTest
{
    internal static async Task Run()
    {
        const int limit = VideoFrameQueue.MaxBytes;
        var queue = new VideoFrameQueue();
        var key = new LiveVideoSample([1], true, [2], 1280, 720);
        var delta = key with { KeyFrame = false };
        var large = key with { AnnexB = new byte[limit / 4 - 1] };

        Check(queue.Offer(delta) == 1 && queue.QueuedBytes == 0, "開始前の差分");
        for (int i = 0; i < 4; i++)
        {
            Check(queue.Offer(large with { KeyFrame = i == 0 }) == 0, "上限までの追加");
        }
        Check(queue.QueuedBytes == limit, "設定を含む上限丁度");
        Check(queue.Offer(delta) == 5 && queue.QueuedBytes == 0, "容量超過時の破棄数");
        Check(!queue.TryRead(out _) && queue.Offer(delta) == 1, "破棄後の差分");
        Check(queue.Offer(key) == 0 && queue.Offer(delta) == 0, "キーフレームで復帰");
        Check(queue.TryRead(out var first) && first.Discontinuous && first.KeyFrame &&
            queue.QueuedBytes == 2, "先頭の不連続フラグと残量");
        Check(queue.TryRead(out var second) && !second.Discontinuous && queue.QueuedBytes == 0,
            "通常フレームの取り出し");

        for (int i = 0; i < 4; i++) queue.Offer(large);
        Check(queue.Offer(key) == 4 && queue.QueuedBytes == 2, "容量超過時に新しいキーフレームで即時復帰");
        Check(queue.TryRead(out var replacement) && replacement.Discontinuous, "容量超過後の不連続フラグ");

        var oversized = key with { AnnexB = new byte[limit] };
        Check(queue.Offer(oversized) == 1 && queue.QueuedBytes == 0 && !queue.TryRead(out _),
            "設定込みで1バイト超過する単独キーフレーム");
        Check(queue.Offer(delta) == 1, "過大フレーム後の差分");
        Check(queue.Offer(key) == 0, "再開");
        for (int i = 1; i < VideoFrameQueue.MaxFrames; i++)
        {
            Check(queue.Offer(delta) == 0, "件数上限までの追加");
        }
        Check(queue.Offer(key) == VideoFrameQueue.MaxFrames && queue.QueuedBytes == 2,
            "件数超過時は新しいキーフレームだけを残す");
        Check(queue.TryRead(out var restart) && restart.Discontinuous, "再開時の不連続フラグ");
        queue.Offer(large);
        Check(queue.Complete() == 1 && queue.Complete() == 0 && queue.QueuedBytes == 0,
            "切断・設定変更時の解放");
        Check(queue.Offer(key) == 1 && !await queue.WaitToReadAsync(CancellationToken.None),
            "完了後の書き込み拒否");

        var idle = new VideoFrameQueue();
        var waiting = idle.WaitToReadAsync(CancellationToken.None).AsTask();
        idle.Complete();
        Check(!await waiting.WaitAsync(TimeSpan.FromSeconds(2)), "切断時に待機中のデコーダーを解放");

        await CheckConcurrent(large);
        Console.WriteLine("PASS: video queue byte and frame limits, IDR recovery, shutdown and concurrent accounting");
    }

    private static async Task CheckConcurrent(LiveVideoSample key)
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        var queue = new VideoFrameQueue();
        const int total = 10000;
        var reader = Task.Run(async () =>
        {
            int read = 0;
            while (await queue.WaitToReadAsync(timeout.Token))
            {
                if (queue.TryRead(out _)) read++;
                Check(queue.QueuedBytes is >= 0 and <= VideoFrameQueue.MaxBytes, "並行読み出し時の残量");
            }
            return read;
        });
        int dropped = 0;
        for (int i = 0; i < total; i++)
        {
            dropped += queue.Offer(key);
            Check(queue.QueuedBytes is >= 0 and <= VideoFrameQueue.MaxBytes, "並行追加時の残量");
        }
        dropped += queue.Complete();
        Check(await reader + dropped == total && queue.QueuedBytes == 0, "並行処理の件数と残量");
    }

    private static void Check(bool result, string name)
    {
        if (!result) throw new InvalidDataException("映像キュー試験失敗 " + name);
    }
}
