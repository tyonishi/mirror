using Mirror.Probe;
using Org.BouncyCastle.Crypto.Parameters;
using Org.BouncyCastle.Security;

internal static class PairingSelfTest
{
    internal static async Task Run()
    {
        using var server=new PairingProbe();
        var random=new SecureRandom();
        var keyA=new Ed25519PrivateKeyParameters(random);
        var keyB=new Ed25519PrivateKeyParameters(random);
        byte[] clientA=keyA.GeneratePublicKey().GetEncoded();
        byte[] clientB=keyB.GeneratePublicKey().GetEncoded();
        var pk=Convert.FromHexString(server.PublicKey);
        var token=CancellationToken.None;

        var policy = new ConnectionPolicy();
        string scope = new('F', 64);

        async Task Verify(Ed25519PrivateKeyParameters client,bool setup,bool approve)
        {
            await server.Exchange("reset",[],token);
            var pub=client.GeneratePublicKey().GetEncoded();
            if(setup && !(await server.Exchange("setup",pub,token))!.SequenceEqual(pk))
                throw new InvalidDataException("Pairing server identity mismatch");
            var ephemeral=new X25519PrivateKeyParameters(random);
            var e=ephemeral.GeneratePublicKey().GetEncoded();
            var response=await server.Exchange("verify",[1,0,0,0,..e,..pub],token);
            if(response?.Length!=96)throw new InvalidDataException("Expected pairing signature");
            byte[] se=response[..32], sig=response[32..], shared=new byte[32];
            ephemeral.GenerateSecret(new X25519PublicKeyParameters(se,0),shared,0);
            using var ctr=PairingProbe.CreateCtr(shared);
            ctr.Transform(sig);
            if(!PairingProbe.Validate(new Ed25519PublicKeyParameters(pk,0),[..se,..e],sig))
                throw new InvalidDataException("Server signature verification failed");
            byte[] ours=PairingProbe.Sign(client,[..e,..se]);ctr.Transform(ours);
            var result=await server.Exchange("verify",[0,0,0,0,..ours],token);
            if(result is null || result.Length!=0)throw new InvalidDataException("Client signature rejected");
            if (policy.Devices.Length == 0)
            {
                policy = policy.Register(scope, server.VerifiedFingerprint);
            }
            else if (policy.Approves(scope, server.VerifiedFingerprint) != (client == keyA))
            {
                throw new InvalidDataException("Reconnect approval identity mismatch.");
            }
            if(approve)server.RememberApproved();
            var derived=await server.Exchange("derive-media",new byte[16],token);
            if(approve ? derived?.Length!=16 : derived is not null)
                throw new InvalidDataException("Session key derivation failed");
            System.Security.Cryptography.CryptographicOperations.ZeroMemory(shared);
        }

        await Verify(keyA,true,true);
        await Verify(keyA,false,true);
        await Verify(keyB,true,false);
        await server.Exchange("reset",[],token);
        var e2=new X25519PrivateKeyParameters(random).GeneratePublicKey().GetEncoded();
        if(await server.Exchange("verify",[1,0,0,0,..e2,..clientB],token) is not null)
            throw new InvalidDataException("Unapproved identity became trusted");
        await Verify(keyB,true,true);
        await Verify(keyA,false,true);
        await Verify(keyB,false,true);
        await server.Exchange("reset",[],token);
        if(await server.Exchange("derive-media",new byte[16],token) is not null)
            throw new InvalidDataException("Unverified media accepted");
        await server.Exchange("setup",clientA,token);
        await server.Exchange("verify",[1,0,0,0,..e2,..clientA],token);
        if(await server.Exchange("verify",new byte[68],token) is not null)
            throw new InvalidDataException("Invalid signature accepted");
        try
        {
            _ = server.VerifiedFingerprint;
            throw new InvalidDataException("Invalid signature exposed a trusted identity.");
        }
        catch (InvalidOperationException) { }
        Console.WriteLine("PASS: managed pairing, signature rejection, two approved identities, unapproved reconnect rejection");
    }
}