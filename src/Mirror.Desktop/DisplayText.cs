using System.Reflection;

namespace Mirror.Desktop;

internal static class DisplayText
{
    // 情報バージョンのプレリリース名を残し、ビルド用のコミット ID だけを省く。
    internal static string Version
    {
        get
        {
            var assembly = typeof(DisplayText).Assembly;
            var info = assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>();
            return FormatVersion(info?.InformationalVersion, assembly.GetName().Version);
        }
    }

    internal static string FormatVersion(string? information, Version? fallback)
    {
        var version = information?.Split('+', 2)[0];
        return string.IsNullOrWhiteSpace(version) ? fallback?.ToString(3) ?? "不明" : version;
    }

    internal static (string Heading, string Status, string First, string Second) Waiting(
        bool ready, bool running, bool error, string receiver)
    {
        if (running && ready)
        {
            return ("接続待機中", "受信準備完了", "iPhoneのコントロールセンターを開く",
                $"「画面ミラーリング」で\n{receiver} を選択");
        }
        if (running)
        {
            return ("受信準備中", "ネットワークを準備しています", "iPhoneを同じLANに接続",
                "「接続待機中」と表示されるまでお待ちください");
        }
        if (error)
        {
            return ("受信開始に失敗", "ネットワークを確認してください", "接続先のLANを確認",
                "「受信開始」からもう一度お試しください");
        }
        return ("受信停止中", "接続を受け付けていません", "iPhoneとPCを同じLANに接続",
            "「受信開始」を押す");
    }
}
