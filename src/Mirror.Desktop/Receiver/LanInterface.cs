using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Buffers.Binary;

namespace Mirror.Probe;

/// <summary>明示選択されたIPv4 LANと、同じサブネットに属する接続元の境界。</summary>
internal sealed record LanInterface(string Name, IPAddress Address, int PrefixLength)
{
    public string DisplayName => $"{Name} ({Address}/{PrefixLength})";

    internal static IReadOnlyList<LanInterface> Available()
    {
        var result=new List<LanInterface>();
        foreach(var adapter in NetworkInterface.GetAllNetworkInterfaces())
        {
            if(adapter.OperationalStatus!=OperationalStatus.Up ||
                adapter.NetworkInterfaceType is NetworkInterfaceType.Loopback or NetworkInterfaceType.Tunnel)continue;
            foreach(var ip in adapter.GetIPProperties().UnicastAddresses)
                if(IsPrivate(ip.Address) && ip.PrefixLength is >=8 and <=30)
                    result.Add(new LanInterface(adapter.Name,ip.Address,ip.PrefixLength));
        }
        return result.DistinctBy(item=>item.Address).OrderBy(item=>item.Name).ToArray();
    }

    internal static bool IsPrivate(IPAddress address)
    {
        if(address.AddressFamily!=AddressFamily.InterNetwork)return false;
        var b=address.GetAddressBytes();
        return b[0]==10 || (b[0]==172 && b[1]>=16 && b[1]<=31) || (b[0]==192 && b[1]==168);
    }

    internal bool Allows(IPAddress remote)
    {
        if(!IsPrivate(Address) || !IsPrivate(remote) || Address.Equals(remote) ||
            PrefixLength is <8 or >30)return false;
        uint local=BinaryPrimitives.ReadUInt32BigEndian(Address.GetAddressBytes());
        uint peer=BinaryPrimitives.ReadUInt32BigEndian(remote.GetAddressBytes());
        uint mask=uint.MaxValue<<(32-PrefixLength);
        uint network=local&mask;
        return (peer&mask)==network && peer!=network && peer!=(network|~mask);
    }

    internal static void SelfTest()
    {
        var lan=new LanInterface("Synthetic",IPAddress.Parse("10.20.32.10"),20);
        if(!lan.Allows(IPAddress.Parse("10.20.47.254")) ||
            !lan.Allows(IPAddress.Parse("10.20.33.1")) ||
            lan.Allows(IPAddress.Parse("10.20.48.1")) ||
            lan.Allows(IPAddress.Parse("10.20.32.0")) ||
            lan.Allows(IPAddress.Parse("10.20.47.255")) ||
            lan.Allows(IPAddress.Parse("10.20.32.10")) ||
            lan.Allows(IPAddress.Parse("8.8.8.8")) ||
            lan.Allows(IPAddress.IPv6Loopback))
            throw new InvalidDataException("LAN boundary test failed.");
        var second=new LanInterface("Synthetic",IPAddress.Parse("172.20.0.2"),24);
        if(!second.Allows(IPAddress.Parse("172.20.0.3")) || second.Allows(IPAddress.Parse("172.20.1.3")))
            throw new InvalidDataException("Second subnet boundary test failed.");
        Console.WriteLine("PASS: multiple private subnets, real prefix masks, self/broadcast/network/outside rejection");
    }
}