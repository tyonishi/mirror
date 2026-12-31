using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace Mirror.Desktop;

public sealed partial class MainWindow
{
    /// <summary>概要と同梱の原文を分け、ライセンス本文は加工しない。</summary>
    private async Task ShowAboutAsync()
    {
        var panel = new StackPanel { Spacing = 10 };
        panel.Children.Add(new TextBlock
        {
            Text = $"Mirror {DisplayText.Version}",
            FontSize = 22,
            FontWeight = Microsoft.UI.Text.FontWeights.SemiBold,
            TextWrapping = TextWrapping.Wrap
        });
        panel.Children.Add(new TextBlock
        {
            Text = "GNU GPL v3 · 無保証\nApple・Microsoft とは提携していません。",
            TextWrapping = TextWrapping.Wrap
        });

        var documents = new (string Name, string File)[]
        {
            ("第三者コンポーネントの通知（原文）", "THIRD_PARTY_NOTICES.md"),
            ("Mirror — GNU GPL v3", "LICENSE"),
            ("応答テーブル — GNU LGPL 2.1", "licenses/LGPL-2.1.txt"),
            ("FFmpeg — GNU LGPL v3", "licenses/FFmpeg-build-LICENSE.txt"),
            ("Bouncy Castle — MIT", "licenses/BouncyCastle-LICENSE.md"),
            ("AirBridge 由来の通知（原文）", "licenses/AirBridge-THIRD_PARTY_NOTICES.md")
        };
        var choices = new ComboBox
        {
            Header = "ライセンスと著作権表示",
            ItemsSource = documents.Select(d => d.Name).Prepend("使用コンポーネントの概要").ToArray(),
            HorizontalAlignment = HorizontalAlignment.Stretch
        };
        panel.Children.Add(choices);

        var overview = new StackPanel { Spacing = 6 };
        void AddSection(string name, string description)
        {
            overview.Children.Add(new TextBlock
            {
                Text = name,
                FontWeight = Microsoft.UI.Text.FontWeights.SemiBold,
                Margin = new Thickness(0, 6, 0, 0),
                TextWrapping = TextWrapping.Wrap
            });
            overview.Children.Add(new TextBlock { Text = description, TextWrapping = TextWrapping.Wrap });
        }

        AddSection("画面表示", "WinUI 3 と Windows App SDK を使用しています。");
        AddSection("音声再生", "FFmpeg の共有ライブラリを使用しています（GNU LGPL v3）。");
        AddSection("暗号処理", "Bouncy Castle を使用しています（MIT）。");
        AddSection("接続の互換処理", "AirBridge 経由で UxPlay のコードと応答テーブルを使用しています。");
        AddSection("原文の確認", "上の一覧から文書を選択してください。その他の同梱資料は licenses フォルダーにあります。");

        var reader = new TextBlock { IsTextSelectionEnabled = true, TextWrapping = TextWrapping.Wrap };
        var scroll = new ScrollViewer
        {
            MaxHeight = 230,
            Padding = new Thickness(0, 0, 12, 0),
            HorizontalScrollMode = ScrollMode.Disabled,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto
        };
        panel.Children.Add(scroll);
        choices.SelectionChanged += (_, _) =>
        {
            int index = choices.SelectedIndex;
            if (index < 0) return;
            if (index == 0)
            {
                scroll.Content = overview;
            }
            else
            {
                try
                {
                    reader.Text = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, documents[index - 1].File));
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    reader.Text = "文書を読み込めませんでした。アプリと一緒に展開したライセンスファイルをご確認ください。";
                }
                scroll.Content = reader;
            }
            scroll.ChangeView(null, 0, null, true);
        };
        choices.SelectedIndex = 0;
        await new ContentDialog
        {
            XamlRoot = Root.XamlRoot,
            RequestedTheme = Root.ActualTheme,
            Title = "バージョン情報",
            Content = panel,
            CloseButtonText = "閉じる"
        }.ShowAsync();
    }
}
