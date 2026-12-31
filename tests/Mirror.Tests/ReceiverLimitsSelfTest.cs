using System.Net;
using System.Net.Sockets;
using Mirror.Desktop;
using Mirror.Probe;

internal static class ReceiverLimitsSelfTest
{
    internal static async Task Run()
    {
        CheckLog();
        using var deadline = new CancellationTokenSource(ControlProbe.VerificationLimit + TimeSpan.FromSeconds(8));
        var token = deadline.Token;
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start(DirectDiscovery.MaxConnections);
        using var receiver = new PairingProbe();
        int callbacks = 0;
        var server = DirectDiscovery.Accept(listener, IPAddress.IsLoopback, token, receiver, null,
            _ => throw new InvalidDataException(), (_, _, _) => throw new InvalidDataException(),
            () => Interlocked.Increment(ref callbacks), _ => Interlocked.Increment(ref callbacks), null);
        try
        {
            using var slow = new TcpClient();
            await slow.ConnectAsync((IPEndPoint)listener.LocalEndpoint, token);
            await slow.GetStream().WriteAsync("GET /info RTSP/1.0\r\n"u8.ToArray(), token);

            using var other = new TcpClient();
            await other.ConnectAsync((IPEndPoint)listener.LocalEndpoint, token);
            using var stream = other.GetStream();
            using var reader = new StreamReader(stream);
            for (int i = 0; i < ControlProbe.MaxUnverifiedRequests; i++)
            {
                await stream.WriteAsync("OPTIONS * RTSP/1.0\r\n\r\n"u8.ToArray(), token);
                if (await reader.ReadLineAsync(token) != "RTSP/1.0 200 OK")
                    throw new InvalidDataException("未完の接続が別の接続を妨げました。");
                while (await reader.ReadLineAsync(token) is { Length: > 0 }) { }
                if (i == 0)
                {
                    using var excess = new TcpClient();
                    await excess.ConnectAsync((IPEndPoint)listener.LocalEndpoint, token);
                    await ExpectClosed(excess.GetStream(), token);
                }
            }
            if (await reader.ReadLineAsync(token) is not null)
                throw new InvalidDataException("未承認要求の件数超過を許可しました。");
            await ExpectClosed(slow.GetStream(), token);
            token.ThrowIfCancellationRequested();
        }
        finally
        {
            deadline.Cancel();
            await server;
        }
        if (callbacks != 0) throw new InvalidDataException("未承認接続が再生状態を変更しました。");
        Console.WriteLine("PASS: concurrent pre-approval TCP, address limit, request limit, partial header timeout");
    }

    private static async Task ExpectClosed(NetworkStream stream, CancellationToken token)
    {
        try
        {
            if (await stream.ReadAsync(new byte[1], token) != 0)
                throw new InvalidDataException("拒否対象に応答しました。");
        }
        catch (IOException ex) when (ex.InnerException is SocketException { SocketErrorCode: SocketError.ConnectionReset }) { }
    }

    private sealed class Clock : TimeProvider
    {
        public long Seconds;
        public override long GetTimestamp() => Seconds * TimestampFrequency;
    }

    private static void CheckLog()
    {
        string path = Path.GetTempFileName();
        try
        {
            var clock = new Clock();
            using (var log = new TimestampedLog(path, clock))
            {
                for (int i = 0; i < 1000; i++) log.WriteLine("initial\r\nline");
                using var snapshot = new StreamReader(new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite));
                if (snapshot.ReadToEnd().Count(c => c == '\n') != TimestampedLog.LinesPerSecond)
                    throw new InvalidDataException("ログ行数制限エラー");
                string line = new string('あ', 512) + "OVERFLOW";
                for (int i = 0; i < 1000; i++)
                {
                    clock.Seconds++;
                    log.WriteLine(line);
                    if (new FileInfo(path).Length > TimestampedLog.MaxBytes)
                        throw new InvalidDataException("ログ容量超過");
                }
                log.WriteLine("latest");
            }
            string contents = File.ReadAllText(path);
            if (contents.Contains("OVERFLOW") || contents.Contains("initial") || !contents.Contains("latest"))
                throw new InvalidDataException("ログ切り詰め後の内容が不正です。");
            Console.WriteLine("PASS: log rate, line length, UTF-8 file limit and rollover");
        }
        finally
        {
            File.Delete(path);
        }
    }
}
