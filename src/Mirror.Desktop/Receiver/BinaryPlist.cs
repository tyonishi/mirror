using System.Buffers.Binary;
using System.Text;

namespace Mirror.Probe;

/// <summary>独立実装の最小バイナリplist書き出し。診断応答で必要な型だけを扱います。</summary>
internal static class BinaryPlist
{
    public static byte[] Write(Dictionary<string, object> root)
    {
        var nodes = new List<byte[]>();
        int top=Add(root,nodes);
        using var output=new MemoryStream();
        output.Write(Encoding.ASCII.GetBytes("bplist00"));
        var offsets=new List<uint>();
        foreach(var node in nodes)
        {
            offsets.Add(checked((uint)output.Position));
            output.Write(node);
        }
        ulong table=(ulong)output.Position;
        foreach(var offset in offsets) Put32(output,offset);
        output.Write(new byte[6]);output.WriteByte(4);output.WriteByte(2);
        Put64(output,(ulong)nodes.Count);Put64(output,(ulong)top);Put64(output,table);
        return output.ToArray();
    }

    private static int Add(object value,List<byte[]> nodes)
    {
        using var item=new MemoryStream();
        switch(value)
        {
            case string text:
                bool ascii=text.All(c=>c<=127);
                byte[] bytes=ascii ? Encoding.ASCII.GetBytes(text) : Encoding.BigEndianUnicode.GetBytes(text);
                Marker(item,ascii?0x50:0x60,ascii?bytes.Length:text.Length);item.Write(bytes);break;
            case byte[] data:
                Marker(item,0x40,data.Length);item.Write(data);break;
            case bool flag:
                item.WriteByte(flag?(byte)9:(byte)8);break;
            case int n when n>=0:
                Int(item,(ulong)n);break;
            case ulong n:
                Int(item,n);break;
            case Dictionary<string,object> dict:
                var pairs=dict.Select(pair=>(Key:Add(pair.Key,nodes),Val:Add(pair.Value,nodes))).ToArray();
                Marker(item,0xd0,pairs.Length);
                foreach(var pair in pairs) Ref(item,pair.Key);
                foreach(var pair in pairs) Ref(item,pair.Val);
                break;
            case object[] list:
                var ids=list.Select(child=>Add(child,nodes)).ToArray();
                Marker(item,0xa0,ids.Length);foreach(var id in ids) Ref(item,id);break;
            default: throw new InvalidDataException("Unsupported plist type");
        }
        int index=nodes.Count;if(index>=65535)throw new InvalidDataException("Too many objects");
        nodes.Add(item.ToArray());return index;
    }

    private static void Marker(Stream s,int marker,int count)
    {
        if(count<15){s.WriteByte((byte)(marker|count));return;}
        s.WriteByte((byte)(marker|15));Int(s,(ulong)count);
    }
    private static void Int(Stream s,ulong n)
    {
        if(n<=byte.MaxValue){s.WriteByte(0x10);s.WriteByte((byte)n);}
        else if(n<=ushort.MaxValue){s.WriteByte(0x11);Ref(s,(int)n);}
        else if(n<=uint.MaxValue){s.WriteByte(0x12);Put32(s,(uint)n);}
        else{ s.WriteByte(0x13);Put64(s,n); }
    }
    private static void Ref(Stream s,int n){Span<byte> b=stackalloc byte[2];BinaryPrimitives.WriteUInt16BigEndian(b,checked((ushort)n));s.Write(b);}
    private static void Put32(Stream s,uint n){Span<byte> b=stackalloc byte[4];BinaryPrimitives.WriteUInt32BigEndian(b,n);s.Write(b);}
    private static void Put64(Stream s,ulong n){Span<byte> b=stackalloc byte[8];BinaryPrimitives.WriteUInt64BigEndian(b,n);s.Write(b);}
}