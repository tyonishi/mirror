using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using System.Reflection;

namespace Mirror.Desktop;

public sealed partial class MainWindow
{
    /// <summary>版情報と公開ライセンス、第三者の著作権表示をアプリ内で確認する。</summary>
    private async Task ShowAboutAsync()
    {
        var version=Assembly.GetExecutingAssembly().GetName().Version?.ToString(3)??"0.1.0";
        var panel=new StackPanel{Spacing=10};
        panel.Children.Add(new TextBlock{Text=$"Mirror {version}",FontSize=24,FontWeight=Microsoft.UI.Text.FontWeights.SemiBold});
        panel.Children.Add(new TextBlock{Text="GNU GPL v3 · 無保証\nApple・Microsoftとは提携していません。",TextWrapping=TextWrapping.Wrap});
        var files=new (string Name,string File)[]
        {
            ("第三者コンポーネント","THIRD_PARTY_NOTICES.md"),
            ("GNU GPL v3","LICENSE"),
            ("GNU LGPL 2.1","licenses/LGPL-2.1.txt"),
            ("FFmpeg LGPL v3","licenses/FFmpeg-build-LICENSE.txt"),
            ("Bouncy Castle","licenses/BouncyCastle-LICENSE.md"),
            ("AirBridge由来の通知","licenses/AirBridge-THIRD_PARTY_NOTICES.md")
        };
        var choices=new ComboBox{Header="ライセンス",ItemsSource=files.Select(f=>f.Name).ToArray(),HorizontalAlignment=HorizontalAlignment.Stretch};
        var content=new TextBox{IsReadOnly=true,AcceptsReturn=true,TextWrapping=TextWrapping.Wrap,Height=230,FontSize=13};
        choices.SelectionChanged+=(_,_) =>
        {
            if(choices.SelectedIndex<0)return;
            try {content.Text=File.ReadAllText(Path.Combine(AppContext.BaseDirectory,files[choices.SelectedIndex].File));}
            catch(IOException){content.Text="ライセンスファイルを読み込めませんでした。公開ソースの付属文書をご確認ください。";}
        };
        panel.Children.Add(choices);
        panel.Children.Add(content);
        choices.SelectedIndex=0;
        await new ContentDialog{XamlRoot=Root.XamlRoot,RequestedTheme=Root.ActualTheme,Title="バージョン情報",Content=panel,CloseButtonText="閉じる"}.ShowAsync();
    }
}