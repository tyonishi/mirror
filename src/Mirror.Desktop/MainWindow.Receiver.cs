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
        WaitingHeading.Text="接続待機中";
        WaitStatus.Text=ready?"受信準備完了":running?"受信準備中":_receiverError?"受信エンジン起動失敗":"受信停止中";
        WaitIndicator.Fill=new SolidColorBrush(ready?Colors.SeaGreen:Windows.UI.Color.FromArgb(255,209,142,25));
        FooterText.Text=ready?"LAN受信待機":running?"受信準備中":"受信停止";
        ReceiverToggle.Content=running?"受信停止":"受信開始";
        ReceiverToggle.IsEnabled=true;
        ReceiverToggle.Visibility=Visibility.Visible;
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
                await new ContentDialog{XamlRoot=Root.XamlRoot,RequestedTheme=Root.ActualTheme,Title="ネットワーク未接続",Content="利用できるプライベートIPv4のLANが見つかりません。",CloseButtonText="閉じる"}.ShowAsync();
                return;
            }
            var select=new ComboBox{Header="受信するネットワーク",ItemsSource=networks.Select(n=>n.DisplayName).ToArray(),SelectedIndex=networks.Count==1?0:-1,HorizontalAlignment=HorizontalAlignment.Stretch};
            var panel=new StackPanel{Spacing=12};
            panel.Children.Add(select);
            panel.Children.Add(new TextBlock{Text="信頼できるLANを選択してください。同じサブネット内の端末から接続でき、接続ごとにこのPCで許可が必要です。",TextWrapping=TextWrapping.Wrap});
            var dialog=new ContentDialog{XamlRoot=Root.XamlRoot,RequestedTheme=Root.ActualTheme,Title="画面ミラーリングの受信",Content=panel,PrimaryButtonText="受信開始",CloseButtonText="キャンセル",DefaultButton=ContentDialogButton.Close,IsPrimaryButtonEnabled=select.SelectedIndex>=0};
            select.SelectionChanged+=(_,_)=>dialog.IsPrimaryButtonEnabled=select.SelectedIndex>=0;
            if(await dialog.ShowAsync()!=ContentDialogResult.Primary || select.SelectedIndex<0)return;
            _receiverError=false;
            _receiverTask=StartReceiver(networks[select.SelectedIndex]);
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
    private async Task<bool> ApproveConnectionAsync(IPAddress address,CancellationToken token)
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
                activeDialog=new ContentDialog
                {
                    XamlRoot=Root.XamlRoot,RequestedTheme=Root.ActualTheme,Title="ミラーリング接続要求",
                    Content=new TextBlock{Text=$"接続元: {address}\nこの端末から画面と音声を受信しますか？",TextWrapping=TextWrapping.Wrap},
                    PrimaryButtonText="今回のみ許可",CloseButtonText="拒否",DefaultButton=ContentDialogButton.Close
                };
                var result=await activeDialog.ShowAsync();
                completion.TrySetResult(!deadline.IsCancellationRequested && result==ContentDialogResult.Primary);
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