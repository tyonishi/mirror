using System.Net;
using Microsoft.UI;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Mirror.Probe;

namespace Mirror.Desktop;

public sealed partial class MainWindow
{
    private bool _receiverError, _receiverReady, _closingReceiver;
    private Task? _receiverTask;
    private bool _selectingNetwork;

    private void SetWaitingStatus(bool ready,bool running)
    {
        _receiverReady=ready;
        if(_preview)return;
        var text = DisplayText.Waiting(ready, running, _receiverError, _receiver);
        WaitingHeading.Text = text.Heading;
        WaitStatus.Text = text.Status;
        StepOne.Text = text.First;
        StepTwo.Text = text.Second;
        WaitIndicator.Fill=new SolidColorBrush(ready?Colors.SeaGreen:Windows.UI.Color.FromArgb(255,209,142,25));
        FooterText.Text=ready?"LAN受信待機":running?"受信準備中":"受信停止";
        ReceiverToggle.Content=running?"受信停止":"受信開始";
        ReceiverToggle.IsEnabled=true;
        ReceiverToggle.Visibility=Visibility.Visible;
    }

    private void StartOnLoad(object sender, RoutedEventArgs e)
    {
        Root.Loaded -= StartOnLoad;
        if (_preview || _closingReceiver || _liveStop is not null || _selectingNetwork) return;
        var policy = ConnectionPolicy.Read(PolicyPath);
        ConfigureTray(policy);
        if (Environment.GetCommandLineArgs().Contains("--no-auto-start")) return;
        if (!policy.AutoStart)
        {
            if (policy.StartInTray) _tray.Hide();
            return;
        }
        try
        {
            var network = policy.StartupNetwork(LanInterface.Available());
            if (network is not null)
            {
                _receiverTask = StartReceiver(network, policy.StartInTray);
                return;
            }
        }
        catch (Exception ex)
        {
            Console.WriteLine("Startup LAN unavailable: " + ex.GetType().Name);
        }
        WaitStatus.Text = "前回のLANを確認できません";
    }

    private async void ToggleReceiver(object sender,RoutedEventArgs e)
    {
        if(_liveStop is not null)
        {
            ReceiverToggle.IsEnabled=false;
            _liveStop.Cancel();
            return;
        }
        if(_selectingNetwork)return;
        _selectingNetwork=true;
        try
        {
            var networks=LanInterface.Available();
            if(networks.Count==0)
            {
                await new ContentDialog{XamlRoot=Root.XamlRoot,RequestedTheme=Root.ActualTheme,Title="受信できるLANがありません",Content="プライベート IPv4 アドレスを使う LAN に接続してください。Windows のネットワーク設定はパブリックでも利用できます。",CloseButtonText="閉じる"}.ShowAsync();
                return;
            }
            var policy = ConnectionPolicy.Read(PolicyPath);
            var network = policy.Select(networks);
            if (network is null)
            {
                var select = new ComboBox
                {
                    Header = "受信するネットワーク", ItemsSource = networks.Select(n => n.DisplayName).ToArray(),
                    SelectedIndex = networks.Count == 1 ? 0 : -1, HorizontalAlignment = HorizontalAlignment.Stretch
                };
                var panel = new StackPanel { Spacing = 12 };
                panel.Children.Add(select);
                panel.Children.Add(new TextBlock
                {
                    Text = "信頼できるLANを選択してください。このLANで登録した端末は自動承認の対象になります。",
                    TextWrapping = TextWrapping.Wrap
                });
                var dialog = new ContentDialog
                {
                    XamlRoot = Root.XamlRoot, RequestedTheme = Root.ActualTheme, Title = "画面ミラーリングの受信",
                    Content = panel, PrimaryButtonText = "受信開始", CloseButtonText = "キャンセル",
                    DefaultButton = ContentDialogButton.Close, IsPrimaryButtonEnabled = select.SelectedIndex >= 0
                };
                select.SelectionChanged += (_, _) => dialog.IsPrimaryButtonEnabled = select.SelectedIndex >= 0;
                if (await dialog.ShowAsync() != ContentDialogResult.Primary || select.SelectedIndex < 0) return;
                network = networks[select.SelectedIndex];
            }
            _receiverError=false;
            _receiverTask=StartReceiver(network);
        }
        catch(Exception ex)
        {
            Console.WriteLine("LAN selection failed: "+ex.GetType().Name);
            _receiverError=true;
            SetWaitingStatus(false,false);
        }
        finally{_selectingNetwork=false;}
    }

    /// <summary>署名検証済みの接続要求について、メディア受信前に利用者の明示許可を得る。</summary>
    private async Task<bool> ApproveConnectionAsync(LanInterface network, IPAddress address, string fingerprint, CancellationToken token)
    {
        var completion=new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        using var deadline=CancellationTokenSource.CreateLinkedTokenSource(token);
        deadline.CancelAfter(TimeSpan.FromSeconds(25));
        ContentDialog? activeDialog=null;
        using var registration=deadline.Token.Register(()=>
        {
            completion.TrySetResult(false);
            DispatcherQueue.TryEnqueue(()=>activeDialog?.Hide());
        });
        if(!DispatcherQueue.TryEnqueue(async ()=>
        {
            if(deadline.IsCancellationRequested){completion.TrySetResult(false);return;}
            try
            {
                if (!network.IsCurrent())
                {
                    _liveStop?.Cancel();
                    completion.TrySetResult(false);
                    return;
                }
                var policy = ConnectionPolicy.Read(PolicyPath);
                _tray.Restore();
                if (policy.Approves(network.Scope, fingerprint))
                {
                    if (!deadline.IsCancellationRequested) _peerIdentity = (network.Scope, fingerprint);
                    completion.TrySetResult(!deadline.IsCancellationRequested);
                    return;
                }
                var panel = new StackPanel { Spacing = 10 };
                panel.Children.Add(new TextBlock
                {
                    Text = $"接続元：{address}  端末ID：{fingerprint[..10]}\nこの端末から画面と音声を受信しますか？",
                    TextWrapping = TextWrapping.Wrap
                });
                var trust = new CheckBox { Content = "このLANで次回から自動承認", IsChecked = false };
                var alias = new TextBox
                {
                    Header = "端末の表示名（任意）", PlaceholderText = "例：自分のiPhone",
                    MaxLength = TrustedDevice.MaxAlias, Visibility = Visibility.Collapsed
                };
                if (!network.CanRemember)
                {
                    panel.Children.Add(new TextBlock
                    {
                        Text = "LANを識別できないため、接続ごとに確認します。",
                        TextWrapping = TextWrapping.Wrap
                    });
                }
                else if (policy.Devices.Length == 0 || (policy.AutoApprove && policy.Devices.Length < ConnectionPolicy.Limit &&
                    !policy.Registered(network.Scope, fingerprint)))
                {
                    panel.Children.Add(trust);
                    panel.Children.Add(alias);
                }
                activeDialog=new ContentDialog
                {
                    XamlRoot=Root.XamlRoot,RequestedTheme=Root.ActualTheme,Title="ミラーリング接続要求",
                    Content = panel,
                    PrimaryButtonText="今回のみ許可",CloseButtonText="拒否",DefaultButton=ContentDialogButton.Close
                };
                trust.Checked += (_, _) =>
                {
                    activeDialog.PrimaryButtonText = "登録して許可";
                    alias.Visibility = Visibility.Visible;
                };
                trust.Unchecked += (_, _) =>
                {
                    activeDialog.PrimaryButtonText = "今回のみ許可";
                    alias.Visibility = Visibility.Collapsed;
                };
                var result = await activeDialog.ShowAsync();
                bool allow = result == ContentDialogResult.Primary && !deadline.IsCancellationRequested && network.IsCurrent();
                if (allow && trust.IsChecked == true && !deadline.IsCancellationRequested &&
                    !ConnectionPolicy.Update(PolicyPath, p => p.Register(network.Scope, fingerprint, alias.Text)))
                {
                    FooterText.Text = "登録に失敗したため今回のみ許可しました";
                }
                if (allow && !deadline.IsCancellationRequested) _peerIdentity = (network.Scope, fingerprint);
                completion.TrySetResult(allow && !deadline.IsCancellationRequested);
            }
            catch(Exception ex)
            {
                Console.WriteLine("Connection confirmation unavailable: "+ex.GetType().Name);
                completion.TrySetResult(false);
            }
            finally{activeDialog=null;}
        }))return false;
        return await completion.Task;
    }
}