using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Mirror.Probe;

namespace Mirror.Desktop;

public sealed partial class MainWindow
{
    private static string PolicyPath => Path.Combine(Path.GetDirectoryName(SettingsPath)!, "connections.json");

    private static ScrollViewer SettingsContent(StackPanel panel)
    {
        panel.Padding = new Thickness(0, 0, 14, 4);
        panel.MinWidth = 300;
        return new ScrollViewer
        {
            Content = panel, MaxHeight = 340, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto
        };
    }

    private void ConfigureTray(ConnectionPolicy policy)
    {
        _tray.HideOnMinimize = policy.MinimizeToTray;
        if (!policy.NeedsTray) _tray.Dispose();
        else if (!_tray.Enable()) FooterText.Text = "トレイを利用できないため通常の最小化を使います";
    }

    private async Task ShowConnectionsAsync()
    {
        var policy = ConnectionPolicy.Read(PolicyPath);
        var startup = new CheckBox { Content = "起動時に前回のLANで受信開始", IsChecked = policy.AutoStart };
        var single = new CheckBox { Content = "候補が1つなら自動選択", IsChecked = policy.AutoSingle };
        var previous = new CheckBox { Content = "複数なら前回のLANを優先", IsChecked = policy.UseLast };
        var auto = new CheckBox { Content = "信頼済み端末を自動承認", IsChecked = policy.AutoApprove,
            IsEnabled = policy.Devices.Length > 0 };
        var panel = new StackPanel { Spacing = 6 };
        panel.Children.Add(startup);
        panel.Children.Add(new TextBlock
        {
            Text = "前回のLANを特定できない場合は停止したまま起動します。",
            TextWrapping = TextWrapping.Wrap
        });
        panel.Children.Add(single);
        panel.Children.Add(previous);
        panel.Children.Add(auto);
        var dialog = new ContentDialog
        {
            XamlRoot = Root.XamlRoot, RequestedTheme = Root.ActualTheme, Title = "接続設定",
            Content = SettingsContent(panel),
            PrimaryButtonText = "適用", CloseButtonText = "閉じる"
        };
        if (await dialog.ShowAsync() != ContentDialogResult.Primary) return;
        if (!ConnectionPolicy.Update(PolicyPath, p => p with
            {
                AutoStart = startup.IsChecked == true,
                AutoSingle = single.IsChecked == true, UseLast = previous.IsChecked == true,
                AutoApprove = auto.IsChecked == true && p.Devices.Length > 0
            }))
        {
            FooterText.Text = "接続設定を保存できませんでした";
        }
    }

    private async Task ShowStartupAsync()
    {
        var policy = ConnectionPolicy.Read(PolicyPath);
        bool? current = LoginStartup.Current();
        var login = new CheckBox
        {
            Content = "Windows ログイン時に起動", IsEnabled = current.HasValue, IsChecked = current == true
        };
        var tray = new CheckBox { Content = "最小化時にタスクトレイへ収納", IsChecked = policy.MinimizeToTray };
        var start = new CheckBox { Content = "起動時にタスクトレイへ収納", IsChecked = policy.StartInTray };
        var after = new CheckBox { Content = "切断後にタスクトレイへ収納", IsChecked = policy.TrayAfterDisconnect };
        var panel = new StackPanel { Spacing = 8 };
        panel.Children.Add(login);
        panel.Children.Add(new TextBlock
        {
            Text = current.HasValue ? "現在のアプリの場所を登録します。移動前に解除してください。" : "ログイン時の起動設定を確認できません。",
            TextWrapping = TextWrapping.Wrap
        });
        panel.Children.Add(start);
        panel.Children.Add(tray);
        panel.Children.Add(after);
        panel.Children.Add(new TextBlock
        {
            Text = "アイコンのクリックで表示、右クリックで終了できます。受信の自動開始は接続設定で変更できます。",
            TextWrapping = TextWrapping.Wrap
        });
        var dialog = new ContentDialog
        {
            XamlRoot = Root.XamlRoot, RequestedTheme = Root.ActualTheme, Title = "起動・タスクトレイ",
            Content = SettingsContent(panel), PrimaryButtonText = "適用", CloseButtonText = "閉じる"
        };
        if (await dialog.ShowAsync() != ContentDialogResult.Primary) return;
        bool saved = ConnectionPolicy.Update(PolicyPath, p => p with
        {
            MinimizeToTray = tray.IsChecked == true,
            StartInTray = start.IsChecked == true,
            TrayAfterDisconnect = after.IsChecked == true
        });
        if (!saved)
        {
            FooterText.Text = "起動設定を保存できませんでした";
            return;
        }
        ConfigureTray(ConnectionPolicy.Read(PolicyPath));
        if (current.HasValue && current != login.IsChecked && !LoginStartup.Set(login.IsChecked == true))
        {
            FooterText.Text = "ログイン時の起動設定を変更できませんでした";
        }
    }

    private async Task ShowDevicesAsync()
    {
        var policy = ConnectionPolicy.Read(PolicyPath);
        var panel = new StackPanel { Spacing = 8 };
        IReadOnlyList<LanInterface> lans = [];
        try { lans = LanInterface.Available(); }
        catch (Exception ex) { Console.WriteLine("LAN labels unavailable: " + ex.GetType().Name); }
        var list = new ComboBox { Header = "端末を選択", HorizontalAlignment = HorizontalAlignment.Stretch };
        var remove = new Button { Content = "この端末を解除" };
        var clear = new Button { Content = "すべて解除" };
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
        buttons.Children.Add(remove);
        buttons.Children.Add(clear);
        panel.Children.Add(list);
        var details = new TextBlock { TextWrapping = TextWrapping.Wrap };
        var alias = new TextBox { Header = "端末の表示名（任意）", MaxLength = TrustedDevice.MaxAlias };
        var rename = new Button { Content = "名前を保存" };
        panel.Children.Add(details);
        panel.Children.Add(alias);
        panel.Children.Add(rename);
        panel.Children.Add(buttons);
        var status = new TextBlock { Text = "解除は即時保存され、次の接続から有効です。", TextWrapping = TextWrapping.Wrap };
        panel.Children.Add(status);

        TrustedDevice? Selected() => list.SelectedIndex >= 0 && list.SelectedIndex < policy.Devices.Length
            ? policy.Devices[list.SelectedIndex] : null;

        void ShowDevice()
        {
            var device = Selected();
            details.Visibility = alias.Visibility = rename.Visibility =
                device is null ? Visibility.Collapsed : Visibility.Visible;
            if (device is null) return;
            details.Text = $"LAN：{device.LanLabel(lans)}\n端末ID：{device.Fingerprint[..10]}\n登録日時：{device.Added.LocalDateTime:yyyy/MM/dd HH:mm}";
            alias.Text = device.Alias ?? "";
        }

        void Refresh(TrustedDevice? keep = null)
        {
            bool any = policy.Devices.Length > 0;
            list.ItemsSource = any ? policy.Devices.Select(d => d.Label).ToArray() : new[] { "登録なし" };
            list.SelectedIndex = keep is null ? 0 : Math.Max(0, Array.FindIndex(policy.Devices,
                d => d.Scope == keep.Scope && d.Fingerprint == keep.Fingerprint));
            list.IsEnabled = remove.IsEnabled = clear.IsEnabled = any;
            ShowDevice();
        }

        list.SelectionChanged += (_, _) => ShowDevice();
        rename.Click += (_, _) =>
        {
            var device = Selected();
            if (device is null) return;
            if (!ConnectionPolicy.Update(PolicyPath, p => p.Rename(device, alias.Text)))
            {
                status.Text = "保存できませんでした。設定を開き直してください。";
                return;
            }
            policy = ConnectionPolicy.Read(PolicyPath);
            UpdatePeerTitle(policy);
            Refresh(device);
            status.Text = "表示名を保存しました。";
        };

        void Revoke(bool all)
        {
            if (list.SelectedIndex < 0 || policy.Devices.Length == 0) return;
            var selected = all ? null : policy.Devices[list.SelectedIndex];
            bool ok = ConnectionPolicy.Update(PolicyPath, p => p.Remove(selected));
            status.Text = ok ? "解除しました。次の接続から有効です。" : "解除できません。受信を停止して再試行してください。";
            policy = ConnectionPolicy.Read(PolicyPath);
            UpdatePeerTitle(policy);
            Refresh();
        }

        remove.Click += (_, _) => Revoke(false);
        clear.Click += (_, _) => Revoke(true);
        Refresh();
        await new ContentDialog
        {
            XamlRoot = Root.XamlRoot, RequestedTheme = Root.ActualTheme, Title = "信頼済み端末の管理",
            Content = SettingsContent(panel), CloseButtonText = "閉じる"
        }.ShowAsync();
    }
}
