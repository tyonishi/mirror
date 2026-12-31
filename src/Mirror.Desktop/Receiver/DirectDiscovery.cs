using System.Buffers.Binary;
using Mirror.Audio;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Security.Cryptography;

namespace Mirror.Probe;

// RFC 6762/6763に基づく探索の比較試験。既存のAirPlayコードを取り込まない。
// iPhoneの明示したIPからの対象質問にだけ応答し、実機の映像は受信しない。
internal static class DirectDiscovery
{
    private static readonly IPAddress Group = IPAddress.Parse("224.0.0.251");
    private const string Service = "_airplay._tcp.local";
    private static string _receiverName = "Mirror";
    private static string Instance => _receiverName + "." + Service;
        private static string Host => "mirror-" + DeviceId.Replace(":", "").ToLowerInvariant() + ".local";
    private const string RaopService = "_raop._tcp.local";
    private static string DeviceId = MakeDeviceId();
    private static string PairingId = Guid.NewGuid().ToString("D");
    private static string RaopInstance => DeviceId.Replace(":", "") + "@" + _receiverName + "." + RaopService;
    private static string? _publicKey;

    private static string MakeDeviceId()
    {
        var bytes=RandomNumberGenerator.GetBytes(6);
        bytes[0]=(byte)((bytes[0] | 2) & 0xfe); // locally administered, unicast
        return string.Join(":",bytes.Select(x=>x.ToString("X2")));
    }

    public static async Task Run(LanInterface network, string receiverName, PairingProbe pairing, string compatPath, Action<LiveVideoSample> onFrame, CancellationToken external, Func<IPAddress, string, CancellationToken, Task<bool>> approval, Action? onDisconnected = null, Action<CancellationTokenSource?>? onSessionChanged = null, AudioPlaybackOptions? audio = null, Action? onReady = null)
    {
        var local=network.Address;
        if(!LanInterface.IsPrivate(local) || network.PrefixLength is <8 or >30)throw new ArgumentException("Invalid LAN interface.");
        _receiverName=NormalizeName(receiverName);
        DeviceId=MakeDeviceId(); PairingId=Guid.NewGuid().ToString("D");
        _publicKey=pairing.PublicKey;
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(external);
        using var udp = new UdpClient(AddressFamily.InterNetwork);
        udp.ExclusiveAddressUse = false;
        udp.Client.SetSocketOption(SocketOptionLevel.Socket, SocketOptionName.ReuseAddress, true);
        udp.Client.Bind(new IPEndPoint(IPAddress.Any, 5353));
        udp.JoinMulticastGroup(Group, local);
        udp.Client.SetSocketOption(SocketOptionLevel.IP, SocketOptionName.MulticastInterface, local.GetAddressBytes());
        udp.Client.SetSocketOption(SocketOptionLevel.IP, SocketOptionName.MulticastTimeToLive, 255);
        using var tcp = new TcpListener(local, 7000);
        tcp.Start(MaxConnections);
        var port = (ushort)((IPEndPoint)tcp.LocalEndpoint).Port;
        var tcpTask = Accept(tcp, network.Allows, timeout.Token, pairing, compatPath,onFrame,approval,onDisconnected,onSessionChanged,audio);
        var responses = 0;
                Console.WriteLine("LAN receiver ready until stopped.");
        try
        {
            await udp.SendAsync(Response(local,port,120),new IPEndPoint(Group,5353),timeout.Token);
            onReady?.Invoke();
            while (!timeout.IsCancellationRequested)
            {
                var packet = await udp.ReceiveAsync(timeout.Token);
                if (!network.Allows(packet.RemoteEndPoint.Address)) continue;
                if (!TryQuery(packet.Buffer, out var unicast)) continue;
                var reply = Response(local, port, 120);
                var endpoint = unicast ? packet.RemoteEndPoint : new IPEndPoint(Group, 5353);
                await udp.SendAsync(reply, endpoint, timeout.Token);
                responses++;
            }
        }
        catch (OperationCanceledException) when (timeout.IsCancellationRequested) { }
        finally
        {
            timeout.Cancel();
            // 試験サービスの寿命を0にして探索キャッシュからの削除を通知する。
            try { await udp.SendAsync(Response(local, port, 0), new IPEndPoint(Group, 5353)); } catch (SocketException) { }
            await tcpTask;
        }
        Console.WriteLine($"Finished: responses={responses}");
    }

    internal const int MaxConnections = 6;
    internal const int MaxPerAddress = 2;

    internal static async Task Accept(TcpListener listener, Func<IPAddress, bool> allows, CancellationToken token,
        PairingProbe pairing, string? compatPath, Action<LiveVideoSample> onFrame,
        Func<IPAddress, string, CancellationToken, Task<bool>> approval, Action? onDisconnected,
        Action<CancellationTokenSource?>? onSessionChanged, AudioPlaybackOptions? audio)
    {
        var clients = new List<(IPAddress Address, Task Work)>();
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(token);
        using var exclusive = new SemaphoreSlim(1, 1);
        try
        {
            while (!token.IsCancellationRequested)
            {
                var client = await listener.AcceptTcpClientAsync(stop.Token);
                var address = ((IPEndPoint)client.Client.RemoteEndPoint!).Address;
                clients.RemoveAll(item => item.Work.IsCompletedSuccessfully);
                if (!allows(address) || clients.Count >= MaxConnections ||
                    clients.Count(item => item.Address.Equals(address)) >= MaxPerAddress)
                {
                    client.Dispose();
                    continue;
                }
                clients.Add((address, ServeClient(client)));
            }
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { }
        finally
        {
            stop.Cancel();
            await Task.WhenAll(clients.Select(item => item.Work));
        }

        async Task ServeClient(TcpClient client)
        {
            using var connection = client;
            using var session = CancellationTokenSource.CreateLinkedTokenSource(stop.Token);
            using var peer = new PairingProbe(pairing);
            bool ownsSession = false;
            try
            {
                await ControlProbe.Serve(client, MakeInfo, session.Token, peer, compatPath, onFrame, true, audio,
                    async (address, cancellation) =>
                    {
                        // 署名検証済みの接続だけが確認画面と再生状態を占有できる。待ち行列は作らない。
                        if (!exclusive.Wait(0, cancellation)) return false;
                        ownsSession = true;
                        onSessionChanged?.Invoke(session);
                        var decision = approval(address, peer.VerifiedFingerprint, cancellation);
                        while (!decision.IsCompleted)
                        {
                            // 確認中は制御ストリームを読まない。未読データを消費せず切断を検出する。
                            if (client.Client.Poll(0, SelectMode.SelectRead) && client.Available == 0)
                            {
                                session.Cancel();
                                return false;
                            }
                            await Task.WhenAny(decision, Task.Delay(250, cancellation));
                            cancellation.ThrowIfCancellationRequested();
                        }
                        return await decision;
                    });
            }
            catch (IOException) { Console.WriteLine("Peer connection closed."); }
            catch (SocketException) { Console.WriteLine("Peer socket failed."); }
            catch (OperationCanceledException) when (session.IsCancellationRequested) { }
            catch
            {
                stop.Cancel();
                throw;
            }
            finally
            {
                if (ownsSession)
                {
                    onSessionChanged?.Invoke(null);
                    onDisconnected?.Invoke();
                    exclusive.Release();
                }
            }
        }
    }

    // DNSの質問名を厳密に読み、対象サービスだけに応答する。圧縮ポインターはループを防ぐ。
    internal static bool TryQuery(byte[] p, out bool unicast)
    {
        unicast = false;
        if (p.Length < 12 || (p[2] & 0x80) != 0) return false;
        int count = (p[4] << 8) | p[5], offset = 12;
        if (count is < 1 or > 64) return false;
        bool match = false;
        try
        {
            for (int i = 0; i < count; i++)
            {
                string name = ReadName(p, ref offset);
                if (offset + 4 > p.Length) return false;
                ushort type = BinaryPrimitives.ReadUInt16BigEndian(p.AsSpan(offset, 2));
                ushort cls = BinaryPrimitives.ReadUInt16BigEndian(p.AsSpan(offset + 2, 2));
                offset += 4;
                if ((cls & 0x7fff) != 1) continue;
                if ((name.Equals(Service, StringComparison.OrdinalIgnoreCase) && type is 12 or 255) ||
                    (name.Equals(Instance, StringComparison.OrdinalIgnoreCase) && type is 16 or 33 or 255) ||
                    (name.Equals(Host, StringComparison.OrdinalIgnoreCase) && type is 1 or 255) ||
                    (_publicKey is not null && ((name.Equals(RaopService, StringComparison.OrdinalIgnoreCase) && type is 12 or 255) || (name.Equals(RaopInstance, StringComparison.OrdinalIgnoreCase) && type is 16 or 33 or 255))))
                {
                    match = true;
                    unicast |= (cls & 0x8000) != 0;
                }
            }
        }
        catch (InvalidDataException) { return false; }
        return match;
    }

    private static string ReadName(byte[] p, ref int offset)
    {
        var labels = new List<string>(); var cursor = offset; bool jumped = false;
        for (int step = 0; step < 128; step++)
        {
            if (cursor >= p.Length) throw new InvalidDataException();
            int n = p[cursor++];
            if ((n & 0xc0) == 0xc0)
            {
                if (cursor >= p.Length) throw new InvalidDataException();
                int target = ((n & 0x3f) << 8) | p[cursor++];
                if (target >= cursor - 2) throw new InvalidDataException();
                if (!jumped) offset = cursor;
                jumped = true; cursor = target; continue;
            }
            if (n == 0) { if (!jumped) offset = cursor; return string.Join(".", labels); }
            if (n > 63 || cursor + n > p.Length) throw new InvalidDataException();
            labels.Add(Encoding.UTF8.GetString(p, cursor, n)); cursor += n;
        }
        throw new InvalidDataException();
    }

    private static byte[] Response(IPAddress local, ushort port, uint ttl) => ExpandedResponse(local,port,ttl);

    private static byte[] ExpandedResponse(IPAddress local, ushort port, uint ttl)
    {
        var packet=new List<byte>{0,0,0x84,0,0,0,0,2,0,0,0,5};
        Record(packet,Service,12,1,ttl,Name(Instance));
        Record(packet,RaopService,12,1,ttl,Name(RaopInstance));
        var srv=new List<byte>();U16(srv,0);U16(srv,0);U16(srv,port);srv.AddRange(Name(Host));
        Record(packet,Instance,33,0x8001,ttl,srv.ToArray());
        // iOSが認識するレガシーミラーリングの互換性プロファイル。診断用途限定。
        Record(packet,Instance,16,0x8001,ttl,Txt(AirplayAttributes()));
        Record(packet,RaopInstance,33,0x8001,ttl,srv.ToArray());
        Record(packet,RaopInstance,16,0x8001,ttl,Txt(RaopAttributes()));
        Record(packet,Host,1,0x8001,ttl,local.GetAddressBytes());
        return packet.ToArray();
    }

    private static string[] AirplayAttributes() => new[]{
        $"deviceid={DeviceId}","features=0x5A7FFEE6","model=AppleTV3,2","srcvers=220.68",
        "flags=0x4",$"pk={_publicKey}",$"pi={PairingId}","vv=2"};
    private static string[] RaopAttributes() => new[]{
        "txtvers=1","ch=2","cn=0,1","et=0,3,5","md=0,1,2","pw=false","tp=UDP","vn=65537",
        "vs=220.68","am=AppleTV3,2","sf=0x4","ft=0x5A7FFEE6",$"pk={_publicKey}"};

    // 実認証ではなく広告照会と能力情報の確認に限る。GET /infoの応答とmDNS広告を同じ値にする。
    private static byte[] MakeInfo(string qualifier)
    {
        if (qualifier == "txtAirPlay") return BinaryPlist.Write(new(){{"txtAirPlay",Txt(AirplayAttributes())}});
        if (qualifier == "txtRAOP") return BinaryPlist.Write(new(){{"txtRAOP",Txt(RaopAttributes())}});
        return BinaryPlist.Write(new()
        {
            {"name",_receiverName},{"deviceID",DeviceId},{"model","AppleTV3,2"},
            {"sourceVersion","220.68"},{"features",0x5A7FFEE6},{"statusFlags",4},{"pi",PairingId},
            {"pk",Convert.FromHexString(_publicKey!)},{"txtAirPlay",Txt(AirplayAttributes())},
            {"displays",new object[]{new Dictionary<string,object>{{"uuid",PairingId},{"width",1920},{"height",1080},{"widthPixels",1920},{"heightPixels",1080},{"maxFPS",60},{"rotation",false}}}}
        });
    }

    internal static string NormalizeName(string value)
    {
        value=value.Trim().Replace('.', '-').Replace('@', '-');
        if(string.IsNullOrWhiteSpace(value) || value.Any(char.IsControl))throw new ArgumentException("Invalid receiver name.");
        // RAOP prefixes a 12-character device ID and @ to the DNS label.
        if(Encoding.UTF8.GetByteCount(value)>50)throw new ArgumentException("Receiver name is too long.");
        return value;
    }

    private static byte[] Txt(IEnumerable<string> values)
    {
        var packet = new List<byte>();
        foreach(var value in values)
        {
            var bytes=Encoding.UTF8.GetBytes(value);
            if(bytes.Length>255) throw new InvalidDataException("TXT too large");
            packet.Add((byte)bytes.Length);
            packet.AddRange(bytes);
        }
        return packet.ToArray();
    }

    private static void Record(List<byte> p,string name,ushort type,ushort cls,uint ttl,byte[] data)
    {
        p.AddRange(Name(name)); U16(p,type); U16(p,cls);
        p.Add((byte)(ttl>>24));p.Add((byte)(ttl>>16));p.Add((byte)(ttl>>8));p.Add((byte)ttl);
        U16(p,(ushort)data.Length);p.AddRange(data);
    }
    private static void U16(List<byte> p,ushort n){p.Add((byte)(n>>8));p.Add((byte)n);}
    private static byte[] Name(string name)
    {
        var p=new List<byte>();
        foreach(var label in name.Split('.')) { var bytes=Encoding.UTF8.GetBytes(label);p.Add((byte)bytes.Length);p.AddRange(bytes); }
        p.Add(0);return p.ToArray();
    }

    // 合成PTR質問・QUビット・応答レコード数・無関係な質問と破損を検証する。
    internal static void SelfTest()
    {
        var q=new List<byte>{0,0,0,0,0,1,0,0,0,0,0,0};q.AddRange(Name(Service));U16(q,12);U16(q,0x8001);
        if(!TryQuery(q.ToArray(),out var unicast)||!unicast) throw new InvalidDataException("PTR/QU failed");
        _publicKey = new string('a',64);
        var response=Response(IPAddress.Parse("192.168.10.20"),7000,120);
        if(response[7]!=2||response[11]!=5||!Encoding.UTF8.GetString(response).Contains("Mirror")) throw new InvalidDataException("RR counts failed");
        var unrelated=new List<byte>{0,0,0,0,0,1,0,0,0,0,0,0};unrelated.AddRange(Name("_http._tcp.local"));U16(unrelated,12);U16(unrelated,1);
        if(TryQuery(unrelated.ToArray(),out _)||TryQuery(q.Take(15).ToArray(),out _)) throw new InvalidDataException("Reject failed");
                Console.WriteLine("PASS: DNS-SD query recognition, PTR/SRV/TXT/A response, malformed/unrelated rejection");
        var raopQuery=new List<byte>{0,0,0,0,0,1,0,0,0,0,0,0};raopQuery.AddRange(Name(RaopService));U16(raopQuery,12);U16(raopQuery,1);
        if(!TryQuery(raopQuery.ToArray(),out _)) throw new InvalidDataException("RAOP query failed");
        var expanded=Response(IPAddress.Parse("192.168.10.20"),7000,120);
        var expandedText=Encoding.ASCII.GetString(expanded);
        if(expanded[7]!=2 || expanded[11]!=5 || expanded.Length>1400 ||
           !expandedText.Contains("pk=") || !expandedText.Contains("pi=") || !expandedText.Contains("_raop"))
            throw new InvalidDataException("Expanded advertisement invalid");
        _publicKey=null;
        Console.WriteLine("PASS: paired AirPlay/RAOP records, public identity fields and size bound");
    }
}