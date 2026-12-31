using System.Net.NetworkInformation;
using System.Net;
using Mirror.Probe;

internal static class ConnectionSelfTest
{
    internal static void Run()
    {
        // Windows の実 API を通す。ランナーの LAN 名やアドレスは出力しない。
        TraySelfTest.Run();
        var available = LanInterface.Available();
        foreach (var nic in NetworkInterface.GetAllNetworkInterfaces())
        {
            if (nic.OperationalStatus != OperationalStatus.Up ||
                nic.NetworkInterfaceType is NetworkInterfaceType.Loopback
                    or NetworkInterfaceType.Tunnel) continue;
            foreach (var ip in nic.GetIPProperties().UnicastAddresses)
            {
                if (LanInterface.IsPrivate(ip.Address) && ip.PrefixLength is >= 8 and <= 30 &&
                    !available.Any(lan => lan.Address.Equals(ip.Address)))
                {
                    throw new InvalidDataException("Windows profile excluded an eligible LAN.");
                }
            }
        }
        var adapter = Guid.NewGuid();
        var profile = Guid.NewGuid();
        var address = new IPAddress(new byte[] { 10, 0, 1, 2 });
        var scope = LanInterface.ScopeFor(adapter, profile, address, 24);
        var other = LanInterface.ScopeFor(adapter, Guid.NewGuid(), address, 24);
        var a = new LanInterface("A", address, 24, scope);
        var b = a with { Scope = other };
        var defaults = new ConnectionPolicy();
        var saved = defaults with { LastScope = scope };
        if (defaults.Select([]) != null || defaults.Select([a]) != a || defaults.Select([a, b]) != null ||
            saved.Select([b, a]) != a || saved.Select([a, a]) != null || saved.Select([b]) != null ||
            (saved with { AutoSingle = false }).Select([a]) != null ||
            (saved with { UseLast = false }).Select([a, b]) != null ||
            scope == LanInterface.ScopeFor(Guid.NewGuid(), profile, address, 24) ||
            scope == LanInterface.ScopeFor(adapter, profile, address, 16) ||
            scope != LanInterface.ScopeFor(adapter, profile, new IPAddress(new byte[] { 10, 0, 1, 4 }), 24))
        {
            throw new InvalidDataException("LAN selection failed.");
        }

        var unknown = a with { Scope = LanInterface.ScopeFor(adapter, Guid.Empty, address, 24) };
        if (unknown.CanRemember || defaults.Select([unknown]) != null ||
            !unknown.Allows(new IPAddress(new byte[] { 10, 0, 1, 3 })) ||
            unknown.Allows(new IPAddress(new byte[] { 10, 0, 2, 3 })) ||
            saved.Register(scope, new string('A', 64)).Approves(unknown.Scope, new string('A', 64)))
        {
            throw new InvalidDataException("Manual-only LAN fallback failed.");
        }

        var startup = saved with { AutoStart = true };
        if (saved.StartupNetwork([a]) != null || (defaults with { AutoStart = true }).StartupNetwork([a]) != null ||
            startup.StartupNetwork([]) != null || startup.StartupNetwork([b]) != null ||
            startup.StartupNetwork([unknown]) != null || startup.StartupNetwork([a, a]) != null ||
            startup.StartupNetwork([b, a]) != a || startup.StartupNetwork([a]) != a)
        {
            throw new InvalidDataException("Unexpected startup LAN.");
        }
        int wifi = LanInterface.DisplayRank(NetworkInterfaceType.Wireless80211, "Wi-Fi", "");
        int wired = LanInterface.DisplayRank(NetworkInterfaceType.Ethernet, "LAN", "");
        if (wifi >= wired || new[] { "VMware", "vEthernet", "Hyper-V", "WSL" }.Any(name =>
            LanInterface.DisplayRank(NetworkInterfaceType.Ethernet, "LAN", name) <= wired))
        {
            throw new InvalidDataException("Unexpected LAN order.");
        }

        var directory = Directory.CreateTempSubdirectory();
        try
        {
            var path = Path.Combine(directory.FullName, "connections.json");
            string first = new('A', 64), second = new('B', 64);
            // alpha.4 の設定に表示名と自動開始フラグはない。
            File.WriteAllText(path, $$"""{"LastScope":"{{scope}}","AutoApprove":true,"Devices":[{"Scope":"{{scope}}","Fingerprint":"{{first}}","Added":"2026-01-01T00:00:00Z"}]}""");
            var legacy = ConnectionPolicy.Read(path);
            if (legacy.MinimizeToTray || legacy.AutoStart || !legacy.Approves(scope, first) || !legacy.Devices[0].Label.Contains(first[..10]) ||
                !ConnectionPolicy.Update(path, p => p.Rename(legacy.Devices[0], "  自分の端末  ") with { AutoStart = true, MinimizeToTray = true }))
            {
                throw new InvalidDataException("Existing registration lost.");
            }
            var named = ConnectionPolicy.Read(path);
            var device = named.Devices[0];
            if (!named.MinimizeToTray || named.PeerTitle(scope, first) != "接続中 · 自分の端末" ||
                named.PeerTitle(other, first) != "接続中" || named.PeerTitle(scope, second) != "接続中" ||
                named.StartupNetwork([a]) != a || device.Label != "自分の端末" || device.LanLabel([a]) != a.DisplayName ||
                !device.LanLabel([b]).Contains("未接続") || !named.Approves(scope, first) || named.Approves(other, first) ||
                ConnectionPolicy.Update(path, p => p.Rename(device, new string('x', 25))) ||
                !ConnectionPolicy.Update(path, p => p.Remove(device)) ||
                ConnectionPolicy.Update(path, p => p.Rename(device, "stale")))
            {
                throw new InvalidDataException("Alias or LAN label failed.");
            }
            Console.WriteLine("PASS: startup scope, LAN ranking, legacy settings, alias persistence and revocation");
            if (ConnectionPolicy.Read(path).AutoApprove ||
                !ConnectionPolicy.Update(path, p => p.Register(scope, first).Register(scope, second, "端末2")))
            {
                throw new InvalidDataException("Trust registration failed.");
            }
            var policy = ConnectionPolicy.Read(path);
            if (!policy.Approves(scope, first) || policy.Approves(other, first) ||
                policy.Approves(scope, new string('C', 64)) || policy.Approves(scope, first[..10]) ||
                (policy with { AutoApprove = false }).Approves(scope, first) ||
                !ConnectionPolicy.Update(path, p => p.Remove(policy.Devices[0])))
            {
                throw new InvalidDataException("Invalid trust decision.");
            }
            var remaining = ConnectionPolicy.Read(path);
            if (remaining.PeerTitle(scope, first) != "接続中" || remaining.Devices.Single().Alias != "端末2" || remaining.Approves(scope, first) || !remaining.Approves(scope, second) ||
                !ConnectionPolicy.Update(path, p => p.Remove(null)) || ConnectionPolicy.Read(path).Devices.Length != 0)
            {
                throw new InvalidDataException("Trust revocation failed.");
            }
            File.WriteAllText(path, """{"AutoApprove":true,"Devices":[null]}""");
            if (ConnectionPolicy.Read(path).AutoApprove) throw new InvalidDataException("Invalid store accepted.");
        }
        finally
        {
            directory.Delete(true);
        }
        Console.WriteLine("PASS: category-independent Windows LANs, manual fallback, selection, scoped trust, revocation and invalid store");
    }
}
