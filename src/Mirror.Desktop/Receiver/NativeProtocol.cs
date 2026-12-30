using System.Runtime.InteropServices;

namespace Mirror.Probe;

/// <summary>Native RTSP syntax validation shared by the receiver and local regression tests.</summary>
internal static class NativeProtocol
{
    [DllImport("Mirror.Native.dll", CallingConvention = CallingConvention.Cdecl)]
    internal static extern int mirror_parse_request(byte[] request, int length, out int header, out int body);
}