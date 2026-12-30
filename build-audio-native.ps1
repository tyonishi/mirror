$ErrorActionPreference = 'Stop'
$root=$PSScriptRoot
# 通常ビルドでは入口で一括検証済み。単独実行時も検証を省略しない。
if ($MyInvocation.PSCommandPath -ne (Join-Path $root 'Build-Mirror.ps1'))
{
    & "$root/scripts/Restore-Dependencies.ps1" -VerifyOnly
}
$deps = Get-Content -LiteralPath "$root/scripts/dependencies.json" -Raw | ConvertFrom-Json -AsHashtable
$zig = Join-Path $root "$($deps.zig.directory)/zig.exe"
$ff = Join-Path $root $deps.ffmpeg.directory
$out=Join-Path $root 'artifacts/audio-codec/runtime'
New-Item -ItemType Directory -Path $out -Force | Out-Null
& $zig cc -target x86_64-windows-gnu -O2 -shared "-I$ff/include" "$root/src/Mirror.Native/AudioDecoder.c" "$ff/lib/libavcodec.dll.a" "$ff/lib/libavutil.dll.a" -o "$out/Mirror.AudioNative.dll"
if($LASTEXITCODE -ne 0){throw "Audio bridge build failed: $LASTEXITCODE"}
foreach($name in @('avcodec-62.dll','avutil-60.dll','swresample-6.dll'))
{
    Copy-Item -LiteralPath "$ff/bin/$name" -Destination $out
}