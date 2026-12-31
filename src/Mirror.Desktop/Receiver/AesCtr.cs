using System.Security.Cryptography;
using Org.BouncyCastle.Crypto;
using Org.BouncyCastle.Crypto.Modes;
using Org.BouncyCastle.Crypto.Parameters;

namespace Mirror.Probe;

/// <summary>接続ごとに独立した AES-128-CTR。SIC は Bouncy Castle での CTR の名称。</summary>
internal sealed class AesCtr : IDisposable
{
    private const int BlockSize = 16;
    private SicBlockCipher? _cipher;
    private readonly byte[] _tail = new byte[BlockSize];
    private int _offset = BlockSize;

    internal AesCtr(byte[] key, byte[] iv)
    {
        if (key.Length != BlockSize) throw new ArgumentException("Expected AES-128 key.", nameof(key));
        if (iv.Length != BlockSize) throw new ArgumentException("Expected full CTR IV.", nameof(iv));

        _cipher = new SicBlockCipher(AesUtilities.CreateEngine());
        _cipher.Init(true, new ParametersWithIV(new KeyParameter(key), iv));
    }

    internal void Transform(Span<byte> data)
    {
        ObjectDisposedException.ThrowIf(_cipher is null, this);
        if (_offset < BlockSize)
        {
            int count = Math.Min(BlockSize - _offset, data.Length);
            ApplyTail(data[..count]);
            data = data[count..];
        }

        while (data.Length >= BlockSize)
        {
            _cipher.ProcessBlock(data, data);
            data = data[BlockSize..];
        }

        if (!data.IsEmpty)
        {
            // SIC はブロック単位。ゼロ入力で得た未使用分だけを次回に持ち越す。
            _tail.AsSpan().Clear();
            _cipher.ProcessBlock(_tail, _tail);
            _offset = 0;
            ApplyTail(data);
        }
    }

    private void ApplyTail(Span<byte> data)
    {
        var mask = _tail.AsSpan(_offset, data.Length);
        for (int i = 0; i < data.Length; i++) data[i] ^= mask[i];
        CryptographicOperations.ZeroMemory(mask);
        _offset += data.Length;
    }

    public void Dispose()
    {
        _cipher = null;
        CryptographicOperations.ZeroMemory(_tail);
    }
}
