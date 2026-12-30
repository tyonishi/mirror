namespace Mirror.VideoDecoder;

/// <summary>Original synthetic H.264 I_PCM test frames. No external video or audio.</summary>
public static class DecoderSelfTest
{
    private sealed class Bits
    {
        private readonly List<byte> _bytes=new();
        private int _used;
        private byte _current;
        public void Bit(int b)
        {
            _current=(byte)((_current<<1)|(b&1));
            if(++_used==8){_bytes.Add(_current);_used=0;_current=0;}
        }
        public void Put(int value,int n){for(int i=n-1;i>=0;i--)Bit(value>>i);}
        public void Ue(int n)
        {
            int code=n+1,bits=0;
            for(int v=code;v!=0;v>>=1)bits++;
            for(int i=1;i<bits;i++)Bit(0);
            Put(code,bits);
        }
        public void Se(int n)=>Ue(n>0?2*n-1:-2*n);
        public void Align(){while(_used!=0)Bit(0);}
        public void Byte(int n){if(_used!=0)throw new InvalidOperationException();_bytes.Add((byte)n);}
        public byte[] Finish()
        {
            Bit(1);Align();
            return _bytes.ToArray();
        }
    }
    private static byte[] Nal(byte header,byte[] rbsp)
    {
        var bytes=new List<byte>{0,0,0,1,header};
        int zero=0;
        foreach(byte value in rbsp)
        {
            if(zero>=2 && value<=3){bytes.Add(3);zero=0;}
            bytes.Add(value);zero=value==0?zero+1:0;
        }
        return bytes.ToArray();
    }

    private static byte[] Configuration(int w,int h)
    {
        var s=new Bits();
        s.Put(66,8);s.Put(0,8);s.Put(w*h>1000000?51:31,8);
        s.Ue(0);s.Ue(0);s.Ue(0);s.Ue(0);s.Ue(1);s.Bit(0);
        s.Ue(w/16-1);s.Ue(h/16-1);s.Bit(1);s.Bit(1);s.Bit(0);s.Bit(0);
        var p=new Bits();
        p.Ue(0);p.Ue(0);p.Bit(0);p.Bit(0);p.Ue(0);p.Ue(0);p.Ue(0);p.Bit(0);p.Put(0,2);
        p.Se(0);p.Se(0);p.Se(0);p.Bit(1);p.Bit(0);p.Bit(0);
        return [..Nal(0x67,s.Finish()),..Nal(0x68,p.Finish())];
    }
    private static byte[] Frame(int width,int height,int frame)
    {
        var bits=new Bits();
        bits.Ue(0);bits.Ue(2);bits.Ue(0);bits.Put(0,4);bits.Ue(frame&15);bits.Put(0,4);
        bits.Bit(0);bits.Bit(0);bits.Se(0);bits.Ue(1);
        for(int y=0;y<height/16;y++)
            for(int x=0;x<width/16;x++)
            {
                bits.Ue(25);bits.Align();
                for(int j=0;j<256;j++)bits.Byte(16+(frame*20+x*7+y*3+j%16)%210);
                for(int j=0;j<64;j++)bits.Byte(128);
                for(int j=0;j<64;j++)bits.Byte(128);
            }
        return Nal(0x65,bits.Finish());
    }

    public static void Run()
    {
        foreach(var (w,h) in new[]{(64,48),(320,240),(240,320),(1920,1088),(1088,1920),(498,1080),(1920,1080),(1920,884)})
        {
            using var decoder=new H264Decoder(w,h);
            int codedW=(w+15)&~15, codedH=(h+15)&~15;
            var config=Configuration(codedW,codedH);
            var output=new List<(int Width,int Height,uint Check)>();
            void Accept(DecodedFrame frame)
            {
                uint hash=0;
                for(int i=0;i<frame.Bgra.Length;i+=137)hash=unchecked(hash*31+frame.Bgra[i]);
                output.Add((frame.Width,frame.Height,hash));
            }
            var elapsed=System.Diagnostics.Stopwatch.StartNew();
            for(int i=0;i<12;i++)decoder.Submit([..config,..Frame(codedW,codedH,i)],true,i==0,Accept);
            decoder.Drain(Accept);elapsed.Stop();
            if(output.Count<6 || output.Any(f=>f.Width!=w || f.Height!=h) ||
                output.Select(f=>f.Check).Distinct().Count()<6)
                throw new InvalidDataException($"Direct decoder fixture failed: {w}x{h}, frames={output.Count}, distinct={output.Select(f=>f.Check).Distinct().Count()}");
            Console.WriteLine($"PASS: Windows H.264 MFT direct NV12/BGRA decode {w}x{h}: {output.Count} output, {output.Select(f=>f.Check).Distinct().Count()} changing synthetic frames; {elapsed.ElapsedMilliseconds}ms including fixture generation");
        }
    }
}