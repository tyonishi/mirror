using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Automation;

namespace Mirror.Desktop;

public sealed partial class MainWindow
{
    private void ToggleAudio(object sender, RoutedEventArgs e)
    {
        _audioOptions.Muted = !_audioOptions.Muted;
        UpdateAudioButton();
    }

    private void UpdateAudioButton()
    {
        if(AudioButton.Content is FontIcon icon)
            icon.Glyph = _audioOptions.Muted ? "\uE74F" : "\uE767";
        string label = _audioOptions.Muted ? "ミュート解除" : "ミュート";
        ToolTipService.SetToolTip(AudioButton,label);
        AutomationProperties.SetName(AudioButton,label);
    }
}