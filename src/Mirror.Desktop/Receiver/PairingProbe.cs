using System.Security.Cryptography;
using System.Text;
using Org.BouncyCastle.Crypto;
using Org.BouncyCastle.Crypto.Parameters;
using Org.BouncyCastle.Crypto.Signers;
using Org.BouncyCastle.Security;

namespace Mirror.Probe;

/// <summary>署名検証とセッション鍵導出。汎用暗号ライブラリを使用し鍵をディスクへ保存しない。</summary>
internal sealed class PairingProbe : IDisposable
{
    private readonly SecureRandom _random=new();
    private readonly Ed25519PrivateKeyParameters _identity;
    private readonly List<byte[]> _approvedPeers;
    private readonly bool _ownsHistory;
    private byte[]? _peer, _clientExchange, _serverExchange, _shared;
    private Ctr? _ctr;
    private bool _verified, _authorized;

    internal PairingProbe()
    {
        _approvedPeers = new();
        _ownsHistory = true;
        _identity=new Ed25519PrivateKeyParameters(_random);
        PublicKey=Convert.ToHexString(_identity.GeneratePublicKey().GetEncoded()).ToLowerInvariant();
    }

    // 受信機の署名用 ID と承認履歴だけを共有し、接続ごとの検証状態は分離する。
    internal PairingProbe(PairingProbe receiver)
    {
        _identity = receiver._identity;
        PublicKey = receiver.PublicKey;
        _approvedPeers = receiver._approvedPeers;
    }

    public string PublicKey { get; }

    internal void Reset()
    {
        _ctr?.Dispose(); _ctr=null;
        if(_shared is not null)CryptographicOperations.ZeroMemory(_shared);
        _peer=_clientExchange=_serverExchange=_shared=null;
        _verified=false; _authorized=false;
    }

    /// <summary>PC側で明示許可された署名済み端末だけを、このアプリ起動中の再接続候補へ追加。</summary>
    internal void RememberApproved()
    {
        if(!_verified || _peer is null)throw new InvalidOperationException("Peer identity is not verified.");
        _authorized=true;
        lock (_approvedPeers)
        {
            if (_approvedPeers.Any(p => p.AsSpan().SequenceEqual(_peer))) return;
            if (_approvedPeers.Count == 32) _approvedPeers.RemoveAt(0);
            _approvedPeers.Add(_peer.ToArray());
        }
    }

    internal Task<byte[]?> Exchange(string command,byte[] body,CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        try
        {
            return Task.FromResult<byte[]?>(command switch
            {
                "reset"=>ResetAndReturn(),
                "setup"=>Setup(body),
                "verify"=>Verify(body),
                "derive-media"=>DeriveMedia(body),
                _=>throw new InvalidDataException("Unknown pairing command.")
            });
        }
        catch(Exception ex) when(ex is ArgumentException or InvalidDataException or CryptoException or InvalidOperationException)
        {
            Reset();
            return Task.FromResult<byte[]?>(null);
        }
    }

    private byte[] ResetAndReturn(){Reset();return [];}

    private byte[] Setup(byte[] body)
    {
        if(body.Length!=32 || _peer is not null)throw new InvalidDataException("Invalid setup.");
        _peer=body.ToArray();
        return _identity.GeneratePublicKey().GetEncoded();
    }

    private byte[] Verify(byte[] body)
    {
        if(body.Length!=68 || _verified)throw new InvalidDataException("Invalid verify.");
        if(body.AsSpan(0,4).SequenceEqual(new byte[]{1,0,0,0}) && _shared is null)
        {
            var presented=body.AsSpan(36,32).ToArray();
            lock (_approvedPeers)
            {
                if (_peer is null && _approvedPeers.Any(p => p.AsSpan().SequenceEqual(presented))) _peer = presented;
            }
            if(_peer is null || !_peer.AsSpan().SequenceEqual(presented))throw new InvalidDataException("Identity mismatch.");
            _clientExchange=body.AsSpan(4,32).ToArray();
            var ephemeral=new X25519PrivateKeyParameters(_random);
            _serverExchange=ephemeral.GeneratePublicKey().GetEncoded();
            _shared=new byte[32];
            ephemeral.GenerateSecret(new X25519PublicKeyParameters(_clientExchange,0),_shared,0);
            _ctr=CreateCtr(_shared);
            var signature=Sign(_identity,[.._serverExchange,.._clientExchange]);
            _ctr.Transform(signature);
            return [.._serverExchange,..signature];
        }
        if(body.AsSpan(0,4).SequenceEqual(new byte[4]) && _shared is not null &&
           _clientExchange is not null && _serverExchange is not null && _peer is not null && _ctr is not null)
        {
            var signature=body.AsSpan(4,64).ToArray();
            _ctr.Transform(signature);
            if(!Validate(new Ed25519PublicKeyParameters(_peer,0),[.._clientExchange,.._serverExchange],signature))
                throw new InvalidDataException("Invalid peer signature.");
            _verified=true;
            return [];
        }
        throw new InvalidDataException("Wrong pairing state.");
    }

    private byte[] DeriveMedia(byte[] body)
    {
        if(!_verified || !_authorized || body.Length!=16 || _shared is null)throw new InvalidDataException("Invalid media state.");
        return Digest16(body,_shared);
    }

    internal static byte[] Sign(Ed25519PrivateKeyParameters key,byte[] data)
    {
        var signer=new Ed25519Signer();signer.Init(true,key);
        signer.BlockUpdate(data,0,data.Length);
        return signer.GenerateSignature();
    }

    internal static bool Validate(Ed25519PublicKeyParameters key,byte[] data,byte[] signature)
    {
        var signer=new Ed25519Signer();signer.Init(false,key);
        signer.BlockUpdate(data,0,data.Length);
        return signer.VerifySignature(signature);
    }

    private static byte[] Digest16(byte[] first,byte[] second)
    {
        byte[] input=[..first,..second], hash=SHA512.HashData(input);
        try{return hash.AsSpan(0,16).ToArray();}
        finally{CryptographicOperations.ZeroMemory(input);CryptographicOperations.ZeroMemory(hash);}
    }

    internal static Ctr CreateCtr(byte[] shared)
    {
        var key=Digest16(Encoding.ASCII.GetBytes("Pair-Verify-AES-Key"),shared);
        var iv=Digest16(Encoding.ASCII.GetBytes("Pair-Verify-AES-IV"),shared);
        try{return new Ctr(key,iv);}
        finally{CryptographicOperations.ZeroMemory(key);CryptographicOperations.ZeroMemory(iv);}
    }

    internal sealed class Ctr : IDisposable
    {
        private readonly Aes _aes=Aes.Create();
        private readonly ICryptoTransform _transform;
        private readonly byte[] _counter,_block=new byte[16];
        private int _offset=16;
        internal Ctr(byte[] key,byte[] iv)
        {
            _aes.Key=key;_aes.Mode=CipherMode.ECB;_aes.Padding=PaddingMode.None;
            _counter=iv.ToArray();_transform=_aes.CreateEncryptor();
        }
        internal void Transform(Span<byte> bytes)
        {
            for(int i=0;i<bytes.Length;i++)
            {
                if(_offset==16)
                {
                    _transform.TransformBlock(_counter,0,16,_block,0);
                    for(int c=15;c>=0;c--)if(++_counter[c]!=0)break;
                    _offset=0;
                }
                bytes[i]^=_block[_offset++];
            }
        }
        public void Dispose(){_transform.Dispose();_aes.Dispose();CryptographicOperations.ZeroMemory(_counter);CryptographicOperations.ZeroMemory(_block);}
    }

    public void Dispose()
    {
        Reset();
        if (_ownsHistory)
        {
            lock (_approvedPeers) _approvedPeers.Clear();
        }
    }
}