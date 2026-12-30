using System.Runtime.InteropServices;
using Windows.Win32;
using Windows.Win32.Foundation;
using Windows.Win32.Media.MediaFoundation;
using Windows.Win32.System.Com;

namespace Mirror.VideoDecoder;

/// <summary>A decoded BGRA frame in memory. No video data is persisted.</summary>
public sealed record DecodedFrame(byte[] Bgra, int Width, int Height);

/// <summary>Single worker-thread Windows H.264 MFT. No third-party runtime decoder.</summary>
public sealed unsafe class H264Decoder : IDisposable
{
    private static readonly Guid DecoderId = new("62CE7E72-4C71-4D20-B15D-452831A87D9D");
    private const int MoreInput = unchecked((int)0xC00D6D72);
    private const int StreamChange = unchecked((int)0xC00D6D61);
    private const int NotAccepting = unchecked((int)0xC00D36B0);
    private const int NoMoreTypes = unchecked((int)0xC00D36B9);
    private IMFTransform* _transform;
    private bool _com;
    private bool _mf;
    private int _width;
    private int _height;
    private int _stride;
    private readonly int _visibleWidth, _visibleHeight;
    private long _sequence;

    public H264Decoder(int width,int height)
    {
        if (width is <16 or >4096 || height is <16 or >4096)
            throw new ArgumentOutOfRangeException(nameof(width));
        _visibleWidth=width; _visibleHeight=height;
        try
        {
            PInvoke.CoInitializeEx(COINIT.COINIT_MULTITHREADED).ThrowOnFailure();
            _com=true;
            PInvoke.MFStartup(PInvoke.MF_VERSION,0).ThrowOnFailure();
            _mf=true;
            PInvoke.CoCreateInstance<IMFTransform>(DecoderId,null,CLSCTX.CLSCTX_INPROC_SERVER,out _transform).ThrowOnFailure();
            IMFMediaType* input=null;
            PInvoke.MFCreateMediaType(&input).ThrowOnFailure();
            try
            {
                SetGuid(input,PInvoke.MF_MT_MAJOR_TYPE,PInvoke.MFMediaType_Video);
                SetGuid(input,PInvoke.MF_MT_SUBTYPE,PInvoke.MFVideoFormat_H264);
                SetUInt64(input,PInvoke.MF_MT_FRAME_SIZE,((ulong)(uint)width<<32)|(uint)height);
                SetUInt64(input,PInvoke.MF_MT_FRAME_RATE,((ulong)60<<32)|1);
                SetUInt64(input,PInvoke.MF_MT_PIXEL_ASPECT_RATIO,((ulong)1<<32)|1);
                Guid interlace=PInvoke.MF_MT_INTERLACE_MODE;
                input->SetUINT32(&interlace,2);
                _transform->SetInputType(0,input,0);
            }
            finally { input->Release(); }
            SetOutput();
            _transform->ProcessMessage(MFT_MESSAGE_TYPE.MFT_MESSAGE_NOTIFY_BEGIN_STREAMING,0);
            _transform->ProcessMessage(MFT_MESSAGE_TYPE.MFT_MESSAGE_NOTIFY_START_OF_STREAM,0);
        }
        catch { Dispose();throw; }
    }

    private static void SetGuid(IMFMediaType* media,Guid attribute,Guid value) => media->SetGUID(&attribute,&value);
    private static void SetUInt64(IMFMediaType* media,Guid attribute,ulong value) => media->SetUINT64(&attribute,value);

    private void SetOutput()
    {
        for(uint i=0;i<64;i++)
        {
            IMFMediaType* media=null;
            try { _transform->GetOutputAvailableType(0,i,&media); }
            catch(COMException e) when(e.HResult==NoMoreTypes){break;}
            if(media==null)continue;
            try
            {
                Guid key=PInvoke.MF_MT_SUBTYPE,value;
                media->GetGUID(&key,&value);
                if(value!=PInvoke.MFVideoFormat_NV12)continue;
                _transform->SetOutputType(0,media,0);
                ulong dim;
                key=PInvoke.MF_MT_FRAME_SIZE;
                media->GetUINT64(&key,&dim);
                _width=checked((int)(dim>>32));_height=checked((int)(dim&0xffffffff));
                if(_width is <16 or >4096 || _height is <16 or >4096 || (_width&1)!=0 || (_height&1)!=0)
                    throw new InvalidDataException("Unsupported NV12 dimensions");
                uint stride;
                key=PInvoke.MF_MT_DEFAULT_STRIDE;
                try { media->GetUINT32(&key,&stride); _stride=checked((int)stride); }
                catch(COMException) { _stride=_width; }
                if(_stride<_width || _stride>8192)throw new InvalidDataException("Invalid video stride");
                return;
            }
            finally { media->Release(); }
        }
        throw new InvalidOperationException("Media Foundation NV12 output unavailable");
    }

    private static IMFSample* Allocate(uint size)
    {
        IMFSample* sample=null;
        IMFMediaBuffer* buffer=null;
        PInvoke.MFCreateSample(&sample).ThrowOnFailure();
        try
        {
            PInvoke.MFCreateMemoryBuffer(size,&buffer).ThrowOnFailure();
            sample->AddBuffer(buffer);
            return sample;
        }
        catch {sample->Release();throw;}
        finally {if(buffer!=null)buffer->Release();}
    }

    public void Submit(ReadOnlySpan<byte> annexB,bool keyFrame,bool discontinuous,Action<DecodedFrame> output)
    {
        if(_transform==null || annexB.Length is <1 or >8*1024*1024)throw new InvalidDataException("Invalid video access unit");
        IMFSample* sample=Allocate(checked((uint)annexB.Length));
        IMFMediaBuffer* input=null;
        try
        {
            sample->ConvertToContiguousBuffer(&input);
            byte* ptr=null;uint max=0,current=0;
            input->Lock(&ptr,&max,&current);
            try { annexB.CopyTo(new Span<byte>(ptr,checked((int)max))); }
            finally {input->Unlock();}
            input->SetCurrentLength(checked((uint)annexB.Length));
            sample->SetSampleTime(_sequence*TimeSpan.TicksPerSecond/60);
            sample->SetSampleDuration(TimeSpan.TicksPerSecond/60);
            Guid flag=PInvoke.MFSampleExtension_CleanPoint;
            sample->SetUINT32(&flag,keyFrame?1u:0u);
            if(discontinuous){flag=PInvoke.MFSampleExtension_Discontinuity;sample->SetUINT32(&flag,1);}
            try{_transform->ProcessInput(0,sample,0);}
            catch(COMException ex) when(ex.HResult==NotAccepting)
            {
                Pull(output);
                _transform->ProcessInput(0,sample,0);
            }
            _sequence++;
        }
        finally
        {
            if(input!=null)input->Release();
            sample->Release();
        }
        Pull(output);
    }

    private void Pull(Action<DecodedFrame> sink)
    {
        for(int i=0;i<32;i++)
        {
            MFT_OUTPUT_STREAM_INFO info=default;
            _transform->GetOutputStreamInfo(0,&info);
            IMFSample* supplied=null;
            if((info.dwFlags&0x100)==0)
            {
                uint size=Math.Max(info.cbSize,checked((uint)(_stride*_height*3/2)));
                supplied=Allocate(size);
            }
            MFT_OUTPUT_DATA_BUFFER result=default;
            result.pSample=supplied;
            uint status=0;
            try
            {
                _transform->ProcessOutput(0,1,&result,&status);
                if(result.pSample!=null)sink(CopyFrame(result.pSample));
            }
            catch(COMException ex) when(ex.HResult==MoreInput) { return; }
            catch(COMException ex) when(ex.HResult==StreamChange) { SetOutput();continue; }
            finally
            {
                if(result.pEvents!=null)result.pEvents->Release();
                if(result.pSample!=null && result.pSample!=supplied)result.pSample->Release();
                if(supplied!=null)supplied->Release();
            }
        }
        throw new InvalidDataException("Decoder output loop limit");
    }

    private DecodedFrame CopyFrame(IMFSample* sample)
    {
        IMFMediaBuffer* buffer=null;
        sample->ConvertToContiguousBuffer(&buffer);
        try
        {
            byte* ptr=null;uint max=0,len=0;
            buffer->Lock(&ptr,&max,&len);
            try
            {
                int ySize=checked(_stride*_height);
                if(len<ySize+ySize/2)throw new InvalidDataException("Short NV12 output");
                // Only the SPS-visible rectangle belongs on screen; the MFT includes macroblock padding.
                if(_visibleWidth>_width || _visibleHeight>_height)throw new InvalidDataException("Decoded frame smaller than visible dimensions");
                var pixels=new byte[checked(_visibleWidth*_visibleHeight*4)];
                fixed(byte* dest=pixels)
                {
                    for(int y=0;y<_visibleHeight;y++)
                    {
                        byte* luma=ptr+y*_stride;
                        byte* chroma=ptr+ySize+(y/2)*_stride;
                        byte* row=dest+y*_visibleWidth*4;
                        for(int x=0;x<_visibleWidth;x++)
                        {
                            int c=Math.Max(0,luma[x]-16),d=chroma[x&~1]-128,e=chroma[(x&~1)+1]-128;
                            row[x*4]=Clamp((298*c+516*d+128)>>8);
                            row[x*4+1]=Clamp((298*c-100*d-208*e+128)>>8);
                            row[x*4+2]=Clamp((298*c+409*e+128)>>8);
                            row[x*4+3]=255;
                        }
                    }
                }
                return new DecodedFrame(pixels,_visibleWidth,_visibleHeight);
            }
            finally{buffer->Unlock();}
        }
        finally{buffer->Release();}
    }
    private static byte Clamp(int value)=>(byte)Math.Clamp(value,0,255);

    public void Drain(Action<DecodedFrame> output)
    {
        _transform->ProcessMessage(MFT_MESSAGE_TYPE.MFT_MESSAGE_NOTIFY_END_OF_STREAM,0);
        _transform->ProcessMessage(MFT_MESSAGE_TYPE.MFT_MESSAGE_COMMAND_DRAIN,0);
        Pull(output);
    }
    public void Dispose()
    {
        if(_transform!=null)
        {
            try{_transform->ProcessMessage(MFT_MESSAGE_TYPE.MFT_MESSAGE_COMMAND_FLUSH,0);}
            catch(COMException){}
            _transform->Release();_transform=null;
        }
        if(_mf){PInvoke.MFShutdown();_mf=false;}
        if(_com){PInvoke.CoUninitialize();_com=false;}
    }
}