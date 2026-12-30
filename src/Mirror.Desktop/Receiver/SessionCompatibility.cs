using System.Runtime.InteropServices;
using System.Security.Cryptography;

namespace Mirror.Probe;

/// <summary>Per-connection adapter to the separately licensed compatibility component.</summary>
internal sealed class SessionCompatibility : IDisposable
{
    private const int ModeCount = 4;
    private readonly IntPtr _library;
    private readonly ReplyFn _reply;
    private readonly DeriveFn _derive;
    private byte[]? _message;
    private bool _started;
    private bool _disposed;

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate int ReplyFn(uint mode, [Out] byte[] output, uint size);
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate int DeriveFn(byte[] message, uint messageSize, byte[] wrapped, uint wrappedSize,
        [Out] byte[] output, uint outputSize);

    public SessionCompatibility(string file)
    {
        _library = NativeLibrary.Load(Path.GetFullPath(file));
        try
        {
            _reply = Marshal.GetDelegateForFunctionPointer<ReplyFn>(NativeLibrary.GetExport(_library, "mirror_fp_reply"));
            _derive = Marshal.GetDelegateForFunctionPointer<DeriveFn>(NativeLibrary.GetExport(_library, "mirror_fp_derive"));
        }
        catch
        {
            NativeLibrary.Free(_library);
            throw;
        }
    }

    public bool Ready => _message is not null;

    public byte[]? Handshake(ReadOnlySpan<byte> request)
    {
        if (_disposed || request.Length < 12 || !request[..4].SequenceEqual("FPLY"u8) || request[4] != 3) return null;
        if (request.Length == 16 && !_started && request[14] < ModeCount)
        {
            var response = new byte[142];
            if (_reply(request[14], response, (uint)response.Length) != 0) return null;
            _started = true;
            return response;
        }
        if (request.Length == 164 && _started && _message is null)
        {
            // 第2要求のモードも上流の配列添字になる。検証前に Ready にしない。
            if (request[12] >= ModeCount)
            {
                return null;
            }
            _message = request.ToArray();
            byte[] response = [0x46,0x50,0x4c,0x59,0x03,0x01,0x04,0,0,0,0,0x14,
                ..request[^20..].ToArray()];
            return response;
        }
        return null;
    }

    public byte[]? Unwrap(ReadOnlySpan<byte> wrapped)
    {
        if (_disposed || _message is null || wrapped.Length != 72) return null;
        var key = new byte[16];
        var copy=wrapped.ToArray();
        try
        {
            if (_derive(_message, (uint)_message.Length, copy, (uint)copy.Length, key, (uint)key.Length) == 0) return key;
            CryptographicOperations.ZeroMemory(key);
            return null;
        }
        finally
        {
            CryptographicOperations.ZeroMemory(copy);
        }
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        if (_message is not null) CryptographicOperations.ZeroMemory(_message);
        NativeLibrary.Free(_library);
    }

    /// <summary>Verify only the local adapter and invalid-input handling, not live media compatibility.</summary>
    public static void SelfTest(string file)
    {
        for (byte mode = 0; mode < ModeCount; mode++)
        {
            using var session = new SessionCompatibility(file);
            byte[] first = new byte[16];
            "FPLY"u8.CopyTo(first);
            first[4] = 3;
            first[14] = mode;
            byte[] second = new byte[164];
            "FPLY"u8.CopyTo(second);
            second[4] = 3;
            second[12] = mode;
            if (session.Handshake(second) is not null || session.Unwrap(new byte[72]) is not null)
                throw new InvalidDataException("Accepted out-of-order handshake");
            CheckInvalidModes(session, first, 14);
            var response = session.Handshake(first);
            if (response is null || response.Length != 142 || !response.AsSpan(0,4).SequenceEqual("FPLY"u8))
                throw new InvalidDataException("Compatibility response absent");
            CheckInvalidModes(session, second, 12);
            if (session.Handshake(second.AsSpan(0, 163)) is not null ||
                session.Handshake([.. second, 0]) is not null || session.Ready)
            {
                throw new InvalidDataException("第2要求の長さが不正です");
            }
            if (session.Handshake(second)?.Length != 32 || !session.Ready ||
                session.Handshake(first) is not null || session.Unwrap(new byte[71]) is not null ||
                session.Unwrap(new byte[73]) is not null)
                throw new InvalidDataException("Adapter state test failed");
        }
        using var rejected = new SessionCompatibility(file);
        if (rejected.Handshake(new byte[16]) is not null) throw new InvalidDataException("Malformed header accepted");
        Console.WriteLine("PASS: licensed compatibility DLL loaded, all four modes, handshake ordering and invalid-input guard");
    }

    private static void CheckInvalidModes(SessionCompatibility session, byte[] request, int offset)
    {
        var invalid = (byte[])request.Clone();
        for (int mode = ModeCount; mode <= byte.MaxValue; mode++)
        {
            invalid[offset] = (byte)mode;
            if (session.Handshake(invalid) is not null || session.Ready)
            {
                throw new InvalidDataException($"不正なモードを受理しました (位置 {offset}, 値 {mode})");
            }
        }
    }
}
