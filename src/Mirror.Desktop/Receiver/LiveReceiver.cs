using System.Net;
using Mirror.Audio;

namespace Mirror.Probe;

internal static class LiveReceiver
{
    internal static async Task Run(LanInterface network,string name,Action<LiveVideoSample> onFrame,CancellationToken token,
        Func<IPAddress, string, CancellationToken, Task<bool>> approval,Action? onDisconnected = null,
        Action<CancellationTokenSource?>? onSessionChanged = null,AudioPlaybackOptions? audio = null,Action? onReady = null)
    {
        if(!network.IsCurrent())
            throw new ArgumentException("Selected LAN address is not available.");
        var compat=Path.Combine(AppContext.BaseDirectory,"Mirror.SessionCompat.dll");
        if(!File.Exists(compat))throw new FileNotFoundException("Session compatibility library is missing.");
        using var pairing=new PairingProbe();
        await DirectDiscovery.Run(network,name,pairing,compat,onFrame,token,approval,onDisconnected,onSessionChanged,audio,onReady);
    }
}