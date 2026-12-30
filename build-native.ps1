$ErrorActionPreference='Stop'
$root=$PSScriptRoot
# 通常ビルドでは入口で一括検証済み。単独実行時も検証を省略しない。
if ($MyInvocation.PSCommandPath -ne (Join-Path $root 'Build-Mirror.ps1'))
{
    & "$root/scripts/Restore-Dependencies.ps1" -VerifyOnly -Name zig
}
$deps = Get-Content -LiteralPath "$root/scripts/dependencies.json" -Raw | ConvertFrom-Json -AsHashtable
$zig = Join-Path $root "$($deps.zig.directory)/zig.exe"
$out=Join-Path $root 'artifacts/native'
New-Item -ItemType Directory -Path $out -Force | Out-Null
& $zig c++ -target x86_64-windows-gnu -shared -O2 -fno-exceptions -fno-rtti "$root/src/Mirror.Native/Protocol.cpp" -o "$out/Mirror.Native.dll"
if($LASTEXITCODE -ne 0){throw "Native compile failed: $LASTEXITCODE"}
& "$root/tests/Test-NativeProtocol.ps1" -DllPath "$out/Mirror.Native.dll"