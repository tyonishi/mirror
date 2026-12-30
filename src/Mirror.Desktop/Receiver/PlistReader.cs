using System.Buffers.Binary;
using System.Text;

namespace Mirror.Probe;

/// <summary>Bounded reader for basic binary property list values in diagnostic SETUP messages.</summary>
internal sealed class PlistReader
{
    private readonly byte[] _bytes;
    private readonly int _table;
    private readonly int _refSize;
    private readonly int[] _offsets;
    private int _budget = 2048;

    private PlistReader(byte[] bytes)
    {
        if (bytes.Length < 40 || bytes.Length > 16384 || !bytes.AsSpan(0,8).SequenceEqual("bplist00"u8))
            throw new InvalidDataException("Invalid plist envelope");
        _bytes = bytes;
        int trailer = bytes.Length - 32;
        int offsetSize = bytes[trailer + 6];
        _refSize = bytes[trailer + 7];
        if (offsetSize is < 1 or > 8 || _refSize is < 1 or > 8) throw new InvalidDataException("Invalid plist sizes");
        int count = checked((int)BinaryPrimitives.ReadUInt64BigEndian(bytes.AsSpan(trailer + 8,8)));
        Top = checked((int)BinaryPrimitives.ReadUInt64BigEndian(bytes.AsSpan(trailer + 16,8)));
        _table = checked((int)BinaryPrimitives.ReadUInt64BigEndian(bytes.AsSpan(trailer + 24,8)));
        if (count is < 1 or > 1024 || Top < 0 || Top >= count || _table < 8 ||
            (long)_table + (long)count * offsetSize > trailer)
            throw new InvalidDataException("Invalid plist table");
        _offsets = new int[count];
        for(int i=0;i<count;i++)
        {
            int cursor = _table + i * offsetSize;
            _offsets[i] = checked((int)ReadUnsigned(ref cursor, offsetSize, trailer));
            if (_offsets[i] < 8 || _offsets[i] >= _table) throw new InvalidDataException("Invalid plist offset");
        }
    }

    private int Top { get; }

    public static Dictionary<string,object> Parse(byte[] bytes)
    {
        var reader = new PlistReader(bytes);
        return reader.Read(reader.Top,0) as Dictionary<string,object> ??
            throw new InvalidDataException("Expected plist dictionary");
    }

    private ulong ReadUnsigned(ref int cursor,int size,int limit)
    {
        if (size < 1 || size > 8 || cursor < 0 || cursor > limit-size) throw new InvalidDataException("Invalid plist number");
        ulong result=0;
        for (int i=0;i<size;i++) result=(result<<8)|_bytes[cursor++];
        return result;
    }

    private int Length(int nibble,ref int cursor)
    {
        if(nibble != 15) return nibble;
        if(cursor>=_table) throw new InvalidDataException("Invalid plist length");
        int tag=_bytes[cursor++];
        if((tag>>4)!=1 || (tag&15)>3) throw new InvalidDataException("Invalid extended length");
        int value=checked((int)ReadUnsigned(ref cursor,1<<(tag&15),_table));
        if(value>16384)throw new InvalidDataException("Oversized plist object");
        return value;
    }

    private object Read(int index,int depth)
    {
        if (depth>12 || --_budget<0 || index<0 || index>=_offsets.Length) throw new InvalidDataException("Plist complexity limit");
        int cursor=_offsets[index], tag=_bytes[cursor++], kind=tag>>4, low=tag&15;
        if (kind==0 && low is 8 or 9) return low==9;
        if (kind==1 && low<=3) return ReadUnsigned(ref cursor,1<<low,_table);
        int len=Length(low,ref cursor);
        switch(kind)
        {
            case 4:
            case 5:
            case 6:
                int bytes=checked(len*(kind==6?2:1));
                if(cursor>_table-bytes) throw new InvalidDataException("Invalid plist contents");
                var span=_bytes.AsSpan(cursor,bytes);
                return kind switch {4=>span.ToArray(),5=>Encoding.ASCII.GetString(span),_=>Encoding.BigEndianUnicode.GetString(span)};
            case 10:
                if (len>256) throw new InvalidDataException("Plist array too large");
                var elements=new object[len];
                for(int i=0;i<len;i++) elements[i]=Read(checked((int)ReadUnsigned(ref cursor,_refSize,_table)),depth+1);
                return elements;
            case 13:
                if(len>256)throw new InvalidDataException("Plist dictionary too large");
                var keys=new int[len];
                for(int i=0;i<len;i++)keys[i]=checked((int)ReadUnsigned(ref cursor,_refSize,_table));
                var dict=new Dictionary<string,object>(StringComparer.Ordinal);
                for(int i=0;i<len;i++)
                {
                    var name=Read(keys[i],depth+1) as string ?? throw new InvalidDataException("Invalid plist key");
                    var value=Read(checked((int)ReadUnsigned(ref cursor,_refSize,_table)),depth+1);
                    if(!dict.TryAdd(name,value))throw new InvalidDataException("Duplicate plist key");
                }
                return dict;
            default: throw new InvalidDataException("Unsupported plist value");
        }
    }

    public static void SelfTest()
    {
        var original=BinaryPlist.Write(new(){{"timingPort",43210},{"streams",new object[]{
            new Dictionary<string,object>{{"type",110},{"streamConnectionID",123456789012345UL}}
        }},{"opaque",new byte[72]}});
        var parsed=Parse(original);
        if((ulong)parsed["timingPort"]!=43210 || ((byte[])parsed["opaque"]).Length!=72 ||
            (ulong)((Dictionary<string,object>)((object[])parsed["streams"])[0])["streamConnectionID"]!=123456789012345UL)
            throw new InvalidDataException("Plist roundtrip mismatch");
        foreach(int size in new[]{1,8,20,original.Length-1})
        {
            try { Parse(original[..size]); throw new Exception("Malformed plist accepted"); }
            catch (InvalidDataException) {}
            catch(OverflowException) {}
        }
        Console.WriteLine("PASS: diagnostic binary plist parsing and malformed data rejection");
    }
}