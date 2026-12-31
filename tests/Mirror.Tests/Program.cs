using System.Net;
using System.Net.Sockets;
using static Mirror.Probe.NativeProtocol;
using System.Text;
using Windows.Networking;
using Windows.Networking.Connectivity;
using Windows.Networking.ServiceDiscovery.Dnssd;
using Windows.Networking.Sockets;
using Windows.Storage.Streams;

// 独自受信エンジンの通信成立性を調べるための試験用入口。
// アプリ本体はこの機能をユーザーの許可なく起動しません。映像・音声・認証データは保持しません。
internal static class Program
{
    private const int MaxRequest = 16384;
    private static readonly byte[] Unsupported = Encoding.ASCII.GetBytes("RTSP/1.0 501 Not Implemented\r\nContent-Length: 0\r\nConnection: close\r\n\r\n");

    /// <summary>ループバックのみの試験、または明示的に指定したLANの探索試験を実行します。</summary>
    private static async Task<int> Main(string[] args)
    {
        try
        {
            if (args.SequenceEqual(new[] { "--plist-fixture" }))
            {
                var fixture = Mirror.Probe.BinaryPlist.Write(new()
                {
                    {"txtAirPlay",new byte[]{3,97,98,99}},{"enabled",true},{"count",123456789},
                    {"title","ミラー"},{"displays",new object[]{new Dictionary<string,object>{{"width",1920},{"height",1080}}}}
                });
                Console.WriteLine(Convert.ToBase64String(fixture));
                return 0;
            }
            if (args.SequenceEqual(new[] { "--self-test" })) { DisplayTextSelfTest.Run(); ConnectionSelfTest.Run(); await SelfTest(); Mirror.Probe.DirectDiscovery.SelfTest(); Mirror.Probe.LanInterface.SelfTest(); await PairingSelfTest.Run(); await ApprovalSelfTest.Run(); return 0; }
            if (args.Length==2 && args[0]=="--audio-self-test") { AudioSelfTest.Run(args[1]); return 0; }
            if (args.SequenceEqual(new[]{"--screenshot-self-test"})) { await ScreenshotSelfTest.Run(); return 0; }
            if (args.SequenceEqual(new[]{"--decoder-self-test"})) { Mirror.VideoDecoder.DecoderSelfTest.Run();return 0; }
            if (args.Length == 2 && args[0] == "--session-self-test")
            {
                Mirror.Probe.SessionCompatibility.SelfTest(args[1]);
                Mirror.Probe.PlistReader.SelfTest();
                AesCtrSelfTest.Run();
                Mirror.Probe.AvcSamples.SelfTest();
                Mirror.Probe.VideoClock.SelfTest();
                await VideoFrameQueueSelfTest.Run();
                await Mirror.Probe.MediaArrivalProbe.SelfTest();
                return 0;
            }
            Console.WriteLine("Mirror.Tests --self-test | --session-self-test <compat DLL> | --decoder-self-test | --audio-self-test <fixture> | --screenshot-self-test");
            return 2;
        }
        catch (Exception e) { Console.Error.WriteLine($"{e.GetType().Name}: {e.Message}"); return 1; }
    }

    /// <summary>要求の本文を保存せず、境界とサイズの妥当性のみを検査します。</summary>
    private static async Task<int> ValidateRequest(Stream stream, CancellationToken token)
    {
        var buffer = new byte[MaxRequest];
        var len = 0;
        while (len < buffer.Length)
        {
            var n = await stream.ReadAsync(buffer.AsMemory(len), token);
            if (n == 0) return -1;
            len += n;
            var status = mirror_parse_request(buffer, len, out _, out _);
            if (status != 1) return status;
        }
        return -1;
    }

    private static async Task SelfTest()
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start(1);
        var endpoint = (IPEndPoint)listener.LocalEndpoint;
        var server = Task.Run(async () =>
        {
            using var client = await listener.AcceptTcpClientAsync(timeout.Token);
            await using var stream = client.GetStream();
            if (await ValidateRequest(stream, timeout.Token) != 0) throw new InvalidDataException("Synthetic request failed");
            await stream.WriteAsync(Unsupported, timeout.Token);
        });
        using var sender = new TcpClient();
        await sender.ConnectAsync(endpoint, timeout.Token);
        await using var input = sender.GetStream();
        await input.WriteAsync(Encoding.ASCII.GetBytes("GET /info RTSP/1.0\r\nCSeq: "), timeout.Token);
        await input.WriteAsync(Encoding.ASCII.GetBytes("1\r\n\r\n"), timeout.Token);
        using var reader = new StreamReader(input, Encoding.ASCII);
        var line = await reader.ReadLineAsync(timeout.Token);
        if (line != "RTSP/1.0 501 Not Implemented") throw new InvalidDataException("Unexpected reply");
        await server;
        Console.WriteLine("PASS: loopback TCP fragmented request -> native validation -> explicit unsupported response");
    }

}
