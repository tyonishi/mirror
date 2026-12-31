using System.Text.Json;

namespace Mirror.Probe;

internal sealed record TrustedDevice(string Scope, string Fingerprint, DateTimeOffset Added, string? Alias = null)
{
    internal const int MaxAlias = 24;
    internal string Label => string.IsNullOrWhiteSpace(Alias) ? $"端末 {Fingerprint[..10]}" : Alias;

    internal string LanLabel(IReadOnlyList<LanInterface> lans)
    {
        var lan = lans.FirstOrDefault(n => n.Scope == Scope);
        return lan is null ? $"未接続のLAN（ID {Scope[..6]}）" : lan.DisplayName;
    }

    internal static string? CleanAlias(string? value)
    {
        if (string.IsNullOrWhiteSpace(value)) return null;
        if (value.Length > MaxAlias || value.Any(char.IsControl)) throw new InvalidOperationException("Invalid alias.");
        return value.Trim();
    }
}

internal sealed record ConnectionPolicy
{
    internal const int Limit = 32;
    public bool StartInTray { get; init; }
    public bool TrayAfterDisconnect { get; init; }
    internal bool NeedsTray => StartInTray || TrayAfterDisconnect || MinimizeToTray;
    public bool MinimizeToTray { get; init; }
    public bool AutoStart { get; init; }
    public bool AutoSingle { get; init; } = true;
    public bool UseLast { get; init; } = true;
    public bool AutoApprove { get; init; }
    public string? LastScope { get; init; }
    public TrustedDevice[] Devices { get; init; } = [];

    internal LanInterface? Select(IReadOnlyList<LanInterface> networks)
    {
        if (networks.Count == 1 && AutoSingle &&
            (LastScope is null || LastScope == networks[0].Scope) && Valid(networks[0].Scope))
        {
            return networks[0];
        }
        if (networks.Count <= 1 || !UseLast || !Valid(LastScope)) return null;
        var matches = networks.Where(n => n.Scope == LastScope).ToArray();
        return matches.Length == 1 ? matches[0] : null;
    }

    // 手動開始時の候補数にかかわらず、自動起動では前回の LAN と一意に一致することが必須。
    internal LanInterface? StartupNetwork(IReadOnlyList<LanInterface> networks)
    {
        if (!AutoStart || !Valid(LastScope)) return null;
        var matches = networks.Where(n => n.Scope == LastScope).ToArray();
        return matches.Length == 1 ? matches[0] : null;
    }

    internal string PeerTitle(string scope, string fingerprint)
    {
        var device = Devices.FirstOrDefault(d => d.Scope == scope && d.Fingerprint == fingerprint);
        return device is null ? "接続中" : $"接続中 · {device.Label}";
    }

    internal bool Registered(string scope, string fingerprint) =>
        Valid(scope) && Valid(fingerprint) && Devices.Any(d => d.Scope == scope && d.Fingerprint == fingerprint);

    internal bool Approves(string scope, string fingerprint) => AutoApprove && Registered(scope, fingerprint);

    internal ConnectionPolicy Register(string scope, string fingerprint, string? alias = null)
    {
        if (!Valid(scope) || !Valid(fingerprint) || Devices.Length >= Limit || Registered(scope, fingerprint))
        {
            throw new InvalidOperationException("Invalid registration.");
        }
        return this with
        {
            AutoApprove = true,
            Devices = [..Devices, new TrustedDevice(scope, fingerprint, DateTimeOffset.UtcNow, TrustedDevice.CleanAlias(alias))]
        };
    }

    internal ConnectionPolicy Rename(TrustedDevice device, string alias)
    {
        var devices = Devices.ToArray();
        int index = Array.IndexOf(devices, device);
        if (index < 0) throw new InvalidOperationException("Registration changed.");
        devices[index] = device with { Alias = TrustedDevice.CleanAlias(alias) };
        return this with { Devices = devices };
    }

    internal ConnectionPolicy Remove(TrustedDevice? device)
    {
        TrustedDevice[] remaining = device is null ? [] : Devices.Where(d => d.Scope != device.Scope || d.Fingerprint != device.Fingerprint).ToArray();
        return this with { Devices = remaining, AutoApprove = AutoApprove && remaining.Length > 0 };
    }

    private static bool Valid(string? value) => value is { Length: 64 } && value.All(char.IsAsciiHexDigit);

    internal static ConnectionPolicy Read(string path)
    {
        try
        {
            using var file = File.OpenRead(path);
            if (file.Length <= 32768 && JsonSerializer.Deserialize<ConnectionPolicy>(file) is { } policy &&
                (policy.LastScope is null || Valid(policy.LastScope)) &&
                policy.Devices is { Length: <= Limit } && policy.Devices.All(d =>
                    d is not null && Valid(d.Scope) && Valid(d.Fingerprint) &&
                    (d.Alias is null || (d.Alias.Length <= TrustedDevice.MaxAlias && !d.Alias.Any(char.IsControl)))))
            {
                return policy;
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException) { }
        return new ConnectionPolicy();
    }

    // 別のウィンドウで解除した登録を、古い設定の保存で復活させない。
    internal static bool Update(string path, Func<ConnectionPolicy, ConnectionPolicy> change)
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            using var gate = File.Open(path + ".lock", FileMode.OpenOrCreate, FileAccess.Write, FileShare.None);
            var next = change(Read(path));
            string temp = path + ".new";
            File.WriteAllText(temp, JsonSerializer.Serialize(next));
            File.Move(temp, path, overwrite: true);
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException)
        {
            return false;
        }
    }
}
