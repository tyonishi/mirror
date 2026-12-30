param([string]$DllPath = (Join-Path $PSScriptRoot '..\artifacts\native\Mirror.Native.dll'))
$ErrorActionPreference = 'Stop'
$dll = (Resolve-Path -LiteralPath $DllPath).Path
$cs = @"
using System;
using System.Runtime.InteropServices;
public static class NativeProtocol {
 [DllImport(@"$dll", CallingConvention=CallingConvention.Cdecl)]
 public static extern int mirror_parse_request(byte[] request, int length, out int header, out int body);
}
"@
Add-Type -TypeDefinition $cs
$cases = @(
 @{ name='GET info'; text="GET /info RTSP/1.0`r`nCSeq: 1`r`n`r`n"; result=0; body=0 },
 @{ name='partial header'; text="GET /info RTSP/1.0`r`nCSeq: "; result=1; body=0 },
 @{ name='partial body'; text="POST /setup RTSP/1.0`r`nContent-Length: 4`r`n`r`nab"; result=1; body=4 },
 @{ name='complete body'; text="POST /setup RTSP/1.0`r`nContent-Length: 4`r`n`r`nabcd"; result=0; body=4 },
 @{ name='header case insensitive'; text="POST /setup RTSP/1.0`r`ncOnTeNt-LeNgTh: 1`r`n`r`na"; result=0; body=1 },
 @{ name='duplicate length'; text="POST /setup RTSP/1.0`r`nContent-Length: 1`r`nContent-Length: 2`r`n`r`na"; result=-1; body=-1 },
 @{ name='invalid length'; text="POST /setup RTSP/1.0`r`nContent-Length: -1`r`n`r`n"; result=-1; body=-1 },
 @{ name='oversized body'; text="POST /setup RTSP/1.0`r`nContent-Length: 1048577`r`n`r`n"; result=-1; body=-1 },
 @{ name='oversized header'; text=("GET /info RTSP/1.0`r`nX-Test: " + ('A' * 16400)); result=-1; body=-1 },
 @{ name='malformed header'; text="GET /info RTSP/1.0`r`nCSeq 1`r`n`r`n"; result=-1; body=-1 }
)
foreach($c in $cases) {
 $bytes = [Text.Encoding]::ASCII.GetBytes($c.text); [int]$h=0; [int]$b=0
 $r = [NativeProtocol]::mirror_parse_request($bytes,$bytes.Length,[ref]$h,[ref]$b)
 if($r -ne $c.result -or ($c.body -ge 0 -and $b -ne $c.body)) {throw "$($c.name): result=$r, body=$b"}
 Write-Output "PASS: $($c.name)"
}
Write-Output "$($cases.Count)/$($cases.Count) native protocol tests passed"
