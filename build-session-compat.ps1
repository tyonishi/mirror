$ErrorActionPreference = 'Stop'
$root = $PSScriptRoot
# 通常ビルドでは入口で一括検証済み。単独実行時も検証を省略しない。
if ($MyInvocation.PSCommandPath -ne (Join-Path $root 'Build-Mirror.ps1'))
{
    & "$root/scripts/Restore-Dependencies.ps1" -VerifyOnly -Name zig
}
$deps = Get-Content -LiteralPath "$root/scripts/dependencies.json" -Raw | ConvertFrom-Json -AsHashtable
$zig = Join-Path $root "$($deps.zig.directory)/zig.exe"
$vendor = Join-Path $root 'src\Mirror.SessionCompat\vendor'
$out = Join-Path $root 'artifacts\session-compat'
New-Item -ItemType Directory -Path $out -Force | Out-Null
$files = @(
    (Join-Path $root 'src\Mirror.SessionCompat\Compat.c'),
    (Join-Path $vendor 'fp_tables.c'),
    (Join-Path $vendor 'playfair\playfair.c'),
    (Join-Path $vendor 'playfair\hand_garble.c'),
    (Join-Path $vendor 'playfair\modified_md5.c'),
    (Join-Path $vendor 'playfair\omg_hax.c'),
    (Join-Path $vendor 'playfair\sap_hash.c')
)
& $zig cc -target x86_64-windows-gnu -shared -O2 -o (Join-Path $out 'Mirror.SessionCompat.dll') @files
if ($LASTEXITCODE -ne 0) { throw "Compatibility build failed: $LASTEXITCODE" }
Copy-Item (Join-Path $root 'src\Mirror.SessionCompat\LICENSE') $out
Copy-Item (Join-Path $root 'src\Mirror.SessionCompat\THIRD_PARTY_NOTICES.md') $out
Get-FileHash (Join-Path $out 'Mirror.SessionCompat.dll') -Algorithm SHA256