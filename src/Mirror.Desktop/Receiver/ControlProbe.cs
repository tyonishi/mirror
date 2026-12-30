using System.Net.Sockets;
using System.Net;
using Mirror.Audio;
using System.Text;
using System.Globalization;

namespace Mirror.Probe;

/// <summary>認証より前の制御メッセージを段階的に検証する独立実装。認証・メディアは未対応として拒否します。</summary>
internal static class ControlProbe
{
    // 断片や探索要求が届いても、署名検証までの期限を延長しない。
    internal const int MaxUnverifiedRequests = 16;
    internal static readonly TimeSpan VerificationLimit = TimeSpan.FromSeconds(10);

    public static async Task Serve(TcpClient client, Func<string, byte[]> info, CancellationToken outer, PairingProbe? pairing = null, string? compatPath = null, Action<LiveVideoSample>? onFrame = null,bool continuous = false, AudioPlaybackOptions? audio = null, Func<IPAddress,CancellationToken,Task<bool>>? approval = null)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(outer);
        timeout.CancelAfter(VerificationLimit);
        var token=timeout.Token;
        await using var stream=client.GetStream();
        var data=new byte[16384];int used=0;
        bool verified = false, recording = false;
        using var compat = compatPath is null ? null : new SessionCompatibility(compatPath);
        await using var media = compat is null ? null : new MediaArrivalProbe(((System.Net.IPEndPoint)client.Client.LocalEndPoint!).Address,((System.Net.IPEndPoint)client.Client.RemoteEndPoint!).Address,token,onFrame,()=>timeout.Cancel(),audio);
        try
        {
            if(pairing is not null) await pairing.Exchange("reset", Array.Empty<byte>(), token);
            for(int request=0;request<128 || (continuous && recording);request++)
            {
                if (!verified && request >= MaxUnverifiedRequests) return;
                int header=0,body=0,result=used == 0 ? 1 : NativeProtocol.mirror_parse_request(data,used,out header,out body);
                while (result==1)
                {
                    if(used==data.Length) return;
                    int n=await stream.ReadAsync(data.AsMemory(used),token);
                    if(n==0)return;
                    used+=n;
                    result=NativeProtocol.mirror_parse_request(data,used,out header,out body);
                }
                if(result!=0){Console.WriteLine("Invalid RTSP header rejected.");return;}
                var head=Encoding.ASCII.GetString(data,0,header).Split("\r\n",StringSplitOptions.None);
                var start=head[0].Split(' ');
                if(start.Length!=3 || start[2] is not ("RTSP/1.0" or "HTTP/1.1"))return;
                string path=start[1];
                if(Uri.TryCreate(path,UriKind.Absolute,out var uri))path=uri.AbsolutePath;
                var seq=head.Skip(1).FirstOrDefault(line=>line.StartsWith("CSeq:",StringComparison.OrdinalIgnoreCase));
                string? sequence=seq is null?null:seq[5..].Trim();
                if(sequence is not null&&!int.TryParse(sequence,NumberStyles.None,CultureInfo.InvariantCulture,out _))return;
                bool isInfo=start[0]=="GET" && path=="/info";
                bool isOptions=start[0]=="OPTIONS";
                string route=path switch {"/info"=>"/info","/pair-setup"=>"/pair-setup","/pair-verify"=>"/pair-verify","/pair-pin-start"=>"/pair-pin-start","/pair-setup-pin"=>"/pair-setup-pin","/fp-setup"=>"/fp-setup",_=>"other"};
                if(isInfo)
                {
                    // 質問に指定された広告レコードのみ返す。本文や端末情報を出力・保存しない。
                    string qualifier=Encoding.ASCII.GetString(data,header,body).Contains("txtAirPlay",StringComparison.Ordinal)?"txtAirPlay":
                        Encoding.ASCII.GetString(data,header,body).Contains("txtRAOP",StringComparison.Ordinal)?"txtRAOP":"all";
                    var payload=info(qualifier);
                    await Reply(stream,start[2],200,"OK",sequence,payload,token);
                    Console.WriteLine("GET /info -> 200 (binary plist, "+qualifier+")");
                }
                else if (pairing is not null && start[0] == "POST" &&
                    (path == "/pair-setup" || path == "/pair-verify"))
                {
                    if ((path == "/pair-setup" && body != 32) || (path == "/pair-verify" && body != 68))
                    {
                        await Reply(stream,start[2],400,"Bad Request",sequence,Array.Empty<byte>(),token);
                        Console.WriteLine("Unsupported pairing message length: "+route+" ("+body+" bytes)");
                        return;
                    }
                    var payload = await pairing.Exchange(path == "/pair-setup" ? "setup" : "verify",
                        data.AsSpan(header,body).ToArray(), token);
                    if(payload is null)
                    {
                        await Reply(stream,start[2],403,"Forbidden",sequence,Array.Empty<byte>(),token);
                        Console.WriteLine("Pairing state/signature rejected.");
                        return;
                    }
                    if (path == "/pair-verify" && payload.Length == 0)
                    {
                        // 署名検証後は UI の確認時間（25 秒）を別に確保する。
                        token.ThrowIfCancellationRequested();
                        timeout.CancelAfter(TimeSpan.FromSeconds(30));
                        if(approval is null || !await approval(((IPEndPoint)client.Client.RemoteEndPoint!).Address,token))
                        {
                            await Reply(stream,start[2],403,"Forbidden",sequence,Array.Empty<byte>(),token);
                            Console.WriteLine("Receiver declined connection.");
                            return;
                        }
                        token.ThrowIfCancellationRequested();
                        timeout.CancelAfter(TimeSpan.FromSeconds(compatPath is null ? 20 : 90));
                        pairing.RememberApproved();
                        verified = true;
                        Console.WriteLine("Receiver approved verified peer.");
                    }
                    await Reply(stream,start[2],200,"OK",sequence,payload,token,"application/octet-stream");
                    Console.WriteLine(route+" -> 200 ("+body+" -> "+payload.Length+" bytes)");
                }
                else if (compat is not null && start[0] == "POST" && path == "/fp-setup")
                {
                    if (!verified)
                    {
                        await Reply(stream,start[2],403,"Forbidden",sequence,Array.Empty<byte>(),token);
                        return;
                    }
                    var payload = compat.Handshake(data.AsSpan(header,body));
                    if (payload is null)
                    {
                        await Reply(stream,start[2],400,"Bad Request",sequence,Array.Empty<byte>(),token);
                        Console.WriteLine("Compatibility handshake rejected.");
                        return;
                    }
                    await Reply(stream,start[2],200,"OK",sequence,payload,token,"application/octet-stream");
                    Console.WriteLine("/fp-setup -> 200 ("+body+" -> "+payload.Length+" bytes)");
                }
                else if (compat is not null && media is not null && compat.Ready && verified && start[0] == "SETUP")
                {
                    try
                    {
                        var setup = PlistReader.Parse(data.AsSpan(header,body).ToArray());
                        byte[] payload=setup.ContainsKey("streams") ? media.Streams(setup) : await media.Initial(setup,compat,pairing,token);
                        await Reply(stream,start[2],200,"OK",sequence,payload,token);
                        Console.WriteLine("SETUP -> 200 (arrival-only session)");
                    }
                    catch(InvalidDataException)
                    {
                        Console.WriteLine("SETUP plist rejected.");
                        await Reply(stream,start[2],400,"Bad Request",sequence,Array.Empty<byte>(),token);
                        return;
                    }
                    catch(OverflowException){Console.WriteLine("SETUP plist rejected.");return;}
                }
                else if (media is not null && compat!.Ready && verified && start[0] is "RECORD" or "SET_PARAMETER" or "FLUSH")
                {
                    await Reply(stream,start[2],200,"OK",sequence,Array.Empty<byte>(),token);
                    if(start[0]=="RECORD" && continuous && !recording)
                    {
                        recording=true;
                        timeout.CancelAfter(Timeout.InfiniteTimeSpan);
                        Console.WriteLine("Personal recording session is no longer time limited.");
                    }
                    Console.WriteLine(start[0]+" -> 200 (arrival-only)");
                }
                else if (media is not null && compat!.Ready && verified && start[0] == "GET_PARAMETER")
                {
                    await Reply(stream,start[2],200,"OK",sequence,Encoding.ASCII.GetBytes("volume: 0.000000\r\n"),token,"text/parameters");
                }
                else if (media is not null && compat!.Ready && verified && start[0] == "POST" && path is "/feedback" or "/command")
                {
                    await Reply(stream,start[2],200,"OK",sequence,Array.Empty<byte>(),token);
                }
                else if (media is not null && compat!.Ready && verified && start[0] == "POST" && path == "/audioMode")
                {
                    try
                    {
                        media.AudioMode(PlistReader.Parse(data.AsSpan(header,body).ToArray()));
                        await Reply(stream,start[2],200,"OK",sequence,Array.Empty<byte>(),token);
                    }
                    catch(InvalidDataException)
                    {
                        await Reply(stream,start[2],400,"Bad Request",sequence,Array.Empty<byte>(),token);
                    }
                    catch(OverflowException)
                    {
                        await Reply(stream,start[2],400,"Bad Request",sequence,Array.Empty<byte>(),token);
                    }
                }
                else if (media is not null && compat!.Ready && verified && start[0] == "TEARDOWN")
                {
                    try
                    {
                        bool endVideo=media.Teardown(body==0?null:PlistReader.Parse(data.AsSpan(header,body).ToArray()));
                        await Reply(stream,start[2],200,"OK",sequence,Array.Empty<byte>(),token);
                        Console.WriteLine("TEARDOWN -> 200; video session ends="+endVideo);
                        if(endVideo)return;
                    }
                    catch(InvalidDataException)
                    {
                        await Reply(stream,start[2],400,"Bad Request",sequence,Array.Empty<byte>(),token);
                    }
                    catch(OverflowException)
                    {
                        await Reply(stream,start[2],400,"Bad Request",sequence,Array.Empty<byte>(),token);
                    }
                }
                else if(isOptions)
                {
                    await Reply(stream,start[2],200,"OK",sequence,Array.Empty<byte>(),token);
                    Console.WriteLine("OPTIONS -> 200");
                }
                else
                {
                    await Reply(stream,start[2],501,"Not Implemented",sequence,Array.Empty<byte>(),token);
                    // 任意のメソッド名や URL に端末名が含まれる場合がある。
                    Console.WriteLine("Unsupported control -> 501");
                    if (media is null || !verified || compat?.Ready != true) return;

                }
                int consumed=header+body;
                Array.Copy(data,consumed,data,0,used-consumed);used-=consumed;
            }
        }
        catch(OperationCanceledException){Console.WriteLine(outer.IsCancellationRequested ? "Control session stopped by caller." : recording ? "Control session ended with media socket." : "Control probe timeout.");}
        catch(IOException){Console.WriteLine("Control connection ended.");}
    }

    private static async Task Reply(NetworkStream stream,string protocol,int code,string reason,string? seq,byte[] payload,CancellationToken token,string? contentType = null)
    {
        var header=new StringBuilder().Append(protocol).Append(' ').Append(code).Append(' ').Append(reason).Append("\r\n");
        if(seq is not null)header.Append("CSeq: ").Append(seq).Append("\r\n");
        header.Append("Server: AirTunes/220.68\r\n");
        if(payload.Length>0 || contentType is not null)header.Append("Content-Type: ").Append(contentType ?? "application/x-apple-binary-plist").Append("\r\n");
        header.Append("Content-Length: ").Append(payload.Length).Append("\r\n\r\n");
        await stream.WriteAsync(Encoding.ASCII.GetBytes(header.ToString()),token);
        if(payload.Length>0)await stream.WriteAsync(payload,token);
    }
}