using System.Runtime.InteropServices;

namespace Mirror.Audio;

internal sealed class AudioDecoder : IDisposable
{
    private nint _decoder;

    [DllImport("Mirror.AudioNative.dll", CallingConvention = CallingConvention.Cdecl)]
    private static extern nint mirror_audio_open(int codec);
    [DllImport("Mirror.AudioNative.dll", CallingConvention = CallingConvention.Cdecl)]
    private static extern int mirror_audio_decode(nint state, byte[] input, int size, [Out] short[] output, int capacity);
    [DllImport("Mirror.AudioNative.dll", CallingConvention = CallingConvention.Cdecl)]
    private static extern void mirror_audio_close(nint state);

    internal AudioDecoder(int codec)
    {
        _decoder = mirror_audio_open(codec);
        if (_decoder == 0) throw new InvalidOperationException("AAC decoder initialization failed.");
    }

    internal int Decode(byte[] input, short[] output) =>
        mirror_audio_decode(_decoder, input, input.Length, output, output.Length);

    public void Dispose()
    {
        if (_decoder != 0) mirror_audio_close(_decoder);
        _decoder = 0;
    }
}

/// <summary>App-local mute state; system volume is never modified.</summary>
public sealed class AudioPlaybackOptions
{
    public volatile bool Muted;
    public Action<bool>? AvailabilityChanged { get; init; }
}