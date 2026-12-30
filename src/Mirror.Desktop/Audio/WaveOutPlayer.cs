using System.Runtime.InteropServices;

namespace Mirror.Audio;

/// <summary>Bounded PCM buffers played on the Windows default audio output.</summary>
internal sealed class WaveOutPlayer : IDisposable
{
    private const uint WaveMapper = uint.MaxValue;
    private const uint Done = 1;
    private readonly List<Buffer> _buffers = new();
    private nint _device;
    private bool _disposed;

    [StructLayout(LayoutKind.Sequential, Pack = 2)]
    private struct Format
    {
        public ushort Tag, Channels;
        public uint SamplesPerSec, AvgBytesPerSec;
        public ushort BlockAlign, BitsPerSample, ExtraSize;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct Header
    {
        public nint Data;
        public uint Length, BytesRecorded;
        public nuint User;
        public uint Flags, Loops;
        public nint Next;
        public nuint Reserved;
    }

    private sealed record Buffer(nint Data, nint Descriptor);
    private static readonly uint HeaderSize = (uint)Marshal.SizeOf<Header>();

    [DllImport("winmm.dll")] private static extern uint waveOutOpen(out nint device, uint id, ref Format format, nint callback, nint instance, uint flags);
    [DllImport("winmm.dll")] private static extern uint waveOutPrepareHeader(nint device, nint header, uint size);
    [DllImport("winmm.dll")] private static extern uint waveOutWrite(nint device, nint header, uint size);
    [DllImport("winmm.dll")] private static extern uint waveOutUnprepareHeader(nint device, nint header, uint size);
    [DllImport("winmm.dll")] private static extern uint waveOutReset(nint device);
    [DllImport("winmm.dll")] private static extern uint waveOutClose(nint device);

    internal WaveOutPlayer()
    {
        var format = new Format { Tag=1, Channels=2, SamplesPerSec=44100, AvgBytesPerSec=176400, BlockAlign=4, BitsPerSample=16 };
        if (waveOutOpen(out _device, WaveMapper, ref format, 0, 0, 0) != 0)
            throw new InvalidOperationException("Windows audio output unavailable.");
    }

    private void Reclaim()
    {
        for (int i=_buffers.Count-1; i>=0; i--)
        {
            var b=_buffers[i];
            if ((Marshal.PtrToStructure<Header>(b.Descriptor).Flags & Done)==0) continue;
            if (waveOutUnprepareHeader(_device,b.Descriptor,HeaderSize)!=0) continue;
            Marshal.FreeHGlobal(b.Descriptor);
            Marshal.FreeHGlobal(b.Data);
            _buffers.RemoveAt(i);
        }
    }

    internal bool Write(short[] pcm, int samples)
    {
        ObjectDisposedException.ThrowIf(_disposed,this);
        if(samples<=0 || samples>pcm.Length) return false;
        Reclaim();
        if(_buffers.Count>=12) return false; // Never accumulate unbounded audio latency.
        nint data=Marshal.AllocHGlobal(checked(samples*2));
        nint descriptor=Marshal.AllocHGlobal((int)HeaderSize);
        var b=new Buffer(data,descriptor);
        bool prepared=false;
        try
        {
            Marshal.Copy(pcm,0,data,samples);
            Marshal.StructureToPtr(new Header { Data=data, Length=(uint)(samples*2) },descriptor,false);
            if(waveOutPrepareHeader(_device,descriptor,HeaderSize)!=0) return false;
            prepared=true;
            if(waveOutWrite(_device,descriptor,HeaderSize)!=0) return false;
            _buffers.Add(b);
            return true;
        }
        finally
        {
            if(!_buffers.Contains(b))
            {
                if(prepared)waveOutUnprepareHeader(_device,descriptor,HeaderSize);
                Marshal.FreeHGlobal(descriptor);
                Marshal.FreeHGlobal(data);
            }
        }
    }

    internal void Clear()
    {
        if(_device==0)return;
        waveOutReset(_device);
        Reclaim();
    }

    public void Dispose()
    {
        if(_disposed)return;
        _disposed=true;
        Clear();
        // Reset returns pending buffers. Retain any exceptionally unreleased
        // driver-owned allocation rather than freeing memory still in use.
        if(_device!=0)waveOutClose(_device);
        _device=0;
    }
}