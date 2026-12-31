using System.Net;
using System.Net.Sockets;
using System.Text;
using Mirror.Probe;
using Org.BouncyCastle.Crypto.Parameters;
using Org.BouncyCastle.Security;

/// <summary>実際のRTSP TCP経路へ模擬端末が接続し、受信許可と拒否の応答を検証。</summary>
internal static class ApprovalSelfTest
{
    internal static async Task Run()
    {
        await Check(false);
        await Check(true);
        await Check(false, disconnectDuringApproval: true);
        await ReceiverLimitsSelfTest.Run();
        Console.WriteLine("PASS: RTSP verified peer approval accepted (200) and denied (403) before media");
    }

    private static async Task Check(bool allowed, bool disconnectDuringApproval = false)
    {
        using var timeout=new CancellationTokenSource(TimeSpan.FromSeconds(12));
        using var receiver=new PairingProbe();
        using var listener=new TcpListener(IPAddress.Loopback,0);
        listener.Start(1);
        string? expectedId = null;
        int confirmations=0;
        int disconnected = 0;
        var prompt = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        var dismissed = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        var serving = DirectDiscovery.Accept(listener, IPAddress.IsLoopback, timeout.Token, receiver, null,
            _ => throw new InvalidDataException(), (address, fingerprint, token) =>
            {
                if (fingerprint != expectedId || !IPAddress.IsLoopback(address)) throw new InvalidDataException("Unexpected test peer.");
                Interlocked.Increment(ref confirmations);
                if (disconnectDuringApproval)
                {
                    token.Register(() => dismissed.TrySetResult(false));
                    prompt.SetResult(true);
                    return dismissed.Task;
                }
                return Task.FromResult(allowed);
            }, () => Interlocked.Increment(ref disconnected), null, null);
        try
        {
            using var device = new TcpClient();
            var verification = Verify(device, allowed, 0);
            if (disconnectDuringApproval)
            {
                await prompt.Task.WaitAsync(timeout.Token);
                device.Close();
                await dismissed.Task.WaitAsync(TimeSpan.FromSeconds(3));
                try
                {
                    await verification;
                    throw new InvalidDataException("Unexpected response after disconnect.");
                }
                catch (Exception ex) when (ex is IOException or ObjectDisposedException) { }
            }
            else
            {
                await verification;
            }
            if (allowed)
            {
                // 別の署名済み端末でも既存セッションを奪えず、確認画面を重ねない。
                using var second = new TcpClient();
                await Verify(second, false, 1);
                if (disconnected != 0) throw new InvalidDataException("Active session was interrupted.");
            }
        }
        finally
        {
            timeout.Cancel();
            await serving;
        }
        if (disconnected != 1) throw new InvalidDataException("Unexpected session cleanup count.");

        async Task Verify(TcpClient device, bool expected, int prior)
        {
            await device.ConnectAsync((IPEndPoint)listener.LocalEndpoint, timeout.Token);
            var stream = device.GetStream();
            var random=new SecureRandom();
            var signing=new Ed25519PrivateKeyParameters(random);
            var publicKey=signing.GeneratePublicKey().GetEncoded();
            expectedId = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(publicKey));
            var ephemeral=new X25519PrivateKeyParameters(random);
            var e=ephemeral.GeneratePublicKey().GetEncoded();
            var p1=await Send(stream,"/pair-setup",publicKey,1,timeout.Token);
            if(p1.Code!=200 || p1.Body.Length!=32)throw new InvalidDataException("Pair setup failed.");
            var p2=await Send(stream,"/pair-verify",[1,0,0,0,..e,..publicKey],2,timeout.Token);
            if(p2.Code!=200 || p2.Body.Length!=96 || confirmations!=prior)throw new InvalidDataException("Premature approval.");
            var se=p2.Body[..32];
            byte[] shared=new byte[32];
            ephemeral.GenerateSecret(new X25519PublicKeyParameters(se,0),shared,0);
            using var ctr=PairingProbe.CreateCtr(shared);
            var sig=p2.Body[32..];ctr.Transform(sig);
            if(!PairingProbe.Validate(new Ed25519PublicKeyParameters(p1.Body,0),[..se,..e],sig))
                throw new InvalidDataException("Server signature rejected.");
            sig=PairingProbe.Sign(signing,[..e,..se]);ctr.Transform(sig);
            var p3=await Send(stream,"/pair-verify",[0,0,0,0,..sig],3,timeout.Token);
            if(p3.Code!=(expected?200:403) || confirmations!=1)
                throw new InvalidDataException("Receiver decision was not enforced.");
        }
    }

    private static async Task<(int Code,byte[] Body)> Send(NetworkStream stream,string path,byte[] body,int seq,CancellationToken token)
    {
        byte[] header=Encoding.ASCII.GetBytes($"POST {path} RTSP/1.0\r\nCSeq: {seq}\r\nContent-Length: {body.Length}\r\n\r\n");
        await stream.WriteAsync(header,token);
        await stream.WriteAsync(body,token);
        var reply=new List<byte>();
        byte[] one=new byte[1];
        while(reply.Count<8192)
        {
            await stream.ReadExactlyAsync(one,token);
            reply.Add(one[0]);
            if(reply.Count>=4 && reply.TakeLast(4).SequenceEqual(new byte[]{13,10,13,10}))break;
        }
        var lines=Encoding.ASCII.GetString(reply.ToArray()).Split("\r\n");
        int code=int.Parse(lines[0].Split(' ')[1]);
        int len=int.Parse(lines.First(l=>l.StartsWith("Content-Length:",StringComparison.OrdinalIgnoreCase)).Split(':')[1]);
        if(len is <0 or >8192)throw new InvalidDataException("Response body bound.");
        byte[] data=new byte[len];
        await stream.ReadExactlyAsync(data,token);
        return(code,data);
    }
}