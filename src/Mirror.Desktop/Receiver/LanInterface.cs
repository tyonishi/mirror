using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Buffers.Binary;

namespace Mirror.Probe;

/// <summary>選択した IPv4 LAN と、同じサブネットに属する接続元の境界。</summary>
internal sealed record LanInterface(string Name, IPAddress Address, int PrefixLength, string Scope = "")
{
    public string DisplayName => $"{Name} ({Address}/{PrefixLength})";

    internal static IReadOnlyList<LanInterface> Available()
    {
        var result = new List<(int Rank, LanInterface Lan)>();
        var profiles = NetworkProfiles.Connected();
        foreach(var adapter in NetworkInterface.GetAllNetworkInterfaces())
        {
            if(adapter.OperationalStatus!=OperationalStatus.Up ||
                adapter.NetworkInterfaceType is NetworkInterfaceType.Loopback or NetworkInterfaceType.Tunnel)continue;
            int rank = DisplayRank(adapter.NetworkInterfaceType, adapter.Name, adapter.Description);
            Guid.TryParse(adapter.Id, out var id);
            profiles.TryGetValue(id, out var profile);
            foreach(var ip in adapter.GetIPProperties().UnicastAddresses)
                if(IsPrivate(ip.Address) && ip.PrefixLength is >=8 and <=30)
                {
                    var scope = ScopeFor(id, profile, ip.Address, ip.PrefixLength);
                    result.Add((rank, new LanInterface(adapter.Name, ip.Address, ip.PrefixLength, scope)));
                }
        }
        return result.OrderBy(item => item.Rank).ThenBy(item => item.Lan.Name)
            .Select(item => item.Lan).DistinctBy(item => item.Address).ToArray();
    }

    // 表示順だけを調整し、仮想アダプターも選べるようにする。
    internal static int DisplayRank(NetworkInterfaceType type, string name, string description)
    {
        string text = name + " " + description;
        string[] virtualNames = ["vEthernet", "Hyper-V", "Virtual", "VMware", "VMnet", "WSL", "VPN", "TAP-", "仮想"];
        if (virtualNames.Any(marker => text.Contains(marker, StringComparison.OrdinalIgnoreCase))) return 3;
        return type switch
        {
            NetworkInterfaceType.Wireless80211 => 0,
            NetworkInterfaceType.Ethernet or NetworkInterfaceType.GigabitEthernet or
                NetworkInterfaceType.FastEthernetFx or NetworkInterfaceType.FastEthernetT => 1,
            _ => 2
        };
    }

    internal static string ScopeFor(Guid adapter, Guid profile, IPAddress address, int prefix)
    {
        if (adapter == Guid.Empty || profile == Guid.Empty) return string.Empty;
        uint subnet = BinaryPrimitives.ReadUInt32BigEndian(address.GetAddressBytes()) & (uint.MaxValue << (32 - prefix));
        byte[] data = [..adapter.ToByteArray(), ..profile.ToByteArray(), ..BitConverter.GetBytes(subnet), (byte)prefix];
        return Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(data));
    }

    internal bool CanRemember => Scope.Length == 64;

    internal bool IsCurrent() => Available().Contains(this);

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