using System.Runtime.InteropServices;

namespace Mirror.Probe;

// Windows Network List Manager の読み取り専用部分。netlistmgr.h の dual インターフェイス順。
internal static class NetworkProfiles
{
    [ComImport, Guid("DCB00000-570F-4A9B-8D69-199FDBA5723B"), InterfaceType(ComInterfaceType.InterfaceIsDual)]
    private interface IManager
    {
        void GetNetworks();
        void GetNetwork();
        IConnections GetNetworkConnections();
    }

    [ComImport, Guid("DCB00006-570F-4A9B-8D69-199FDBA5723B"), InterfaceType(ComInterfaceType.InterfaceIsDual)]
    private interface IConnections
    {
        void NewEnum();
        void Next(uint count, out IConnection connection, ref uint fetched);
    }

    [ComImport, Guid("DCB00005-570F-4A9B-8D69-199FDBA5723B"), InterfaceType(ComInterfaceType.InterfaceIsDual)]
    private interface IConnection
    {
        INetwork GetNetwork();
        void Internet();
        void Connected();
        void Connectivity();
        void ConnectionId();
        Guid GetAdapterId();
    }

    [ComImport, Guid("DCB00002-570F-4A9B-8D69-199FDBA5723B"), InterfaceType(ComInterfaceType.InterfaceIsDual)]
    private interface INetwork
    {
        void GetName();
        void SetName();
        void GetDescription();
        void SetDescription();
        Guid GetNetworkId();
    }

    // プロファイルは同じ LAN の識別にのみ使用し、Windows の分類で受信を制限しない。
    internal static Dictionary<Guid, Guid> Connected()
    {
        try
        {
            return ReadConnections();
        }
        catch (Exception ex) when (ex is COMException or UnauthorizedAccessException or InvalidCastException or TypeLoadException)
        {
            // 識別できなくても手動選択と今回のみの許可は利用できる。
            return new();
        }
    }

    private static Dictionary<Guid, Guid> ReadConnections()
    {
        var type = Type.GetTypeFromCLSID(new Guid("DCB00C01-570F-4A9B-8D69-199FDBA5723B"), true)!;
        var manager = (IManager)Activator.CreateInstance(type)!;
        var connections = manager.GetNetworkConnections();
        var profiles = new Dictionary<Guid, Guid>();
        while (true)
        {
            uint fetched = 0;
            connections.Next(1, out var connection, ref fetched);
            if (fetched == 0) return profiles;
            var adapter = connection.GetAdapterId();
            var network = connection.GetNetwork();
            var id = network.GetNetworkId();
            if (profiles.TryGetValue(adapter, out var previous) && previous != id)
            {
                id = Guid.Empty;
            }
            profiles[adapter] = id;
        }
    }
}
