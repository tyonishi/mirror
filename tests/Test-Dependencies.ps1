# 外部通信や実行ファイルを使わず、小さな ZIP と一時ディレクトリで検証する。
$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
$work = Join-Path ([IO.Path]::GetTempPath()) ([IO.Path]::GetRandomFileName())
$restore = Join-Path $work 'scripts/Restore-Dependencies.ps1'

function Assert-Rejected([scriptblock]$Action, [string]$Reason)
{
    try { & $Action | Out-Null }
    catch
    {
        if ($_.Exception.Message -notlike "$Reason*") { throw }
        Write-Output "PASS: $Reason"
        return
    }
    throw "Invalid cache accepted: $Reason"
}

try
{
    [void][IO.Directory]::CreateDirectory("$work/scripts")
    Copy-Item -LiteralPath "$root/scripts/Restore-Dependencies.ps1" -Destination $restore
    Copy-Item -Path "$root/*.ps1" -Destination $work
    $deps = Get-Content -LiteralPath "$root/scripts/dependencies.json" -Raw | ConvertFrom-Json -AsHashtable
    foreach ($id in @('zig','ffmpeg'))
    {
        $dep = $deps[$id]
        $base = Join-Path $work $dep.directory
        $archive = Join-Path $work $dep.archive
        [void][IO.Directory]::CreateDirectory("$base/bin")
        [IO.File]::WriteAllText("$base/bin/sample", 'good')
        $dep.url = 'https://example.invalid/'
        if ($id -eq 'zig') { [IO.File]::WriteAllText("$base/zig.exe", 'test') }
        else { [IO.File]::WriteAllText("$base/bin/avcodec-62.dll", 'good') }
        [IO.Compression.ZipFile]::CreateFromDirectory($base, $archive, 'Optimal', $true)
        $dep.sha256 = (Get-FileHash -LiteralPath $archive -Algorithm SHA256).Hash
        [IO.Directory]::Delete($base, $true)
    }
    $deps | ConvertTo-Json -Depth 5 | Set-Content -LiteralPath "$work/scripts/dependencies.json"
    Assert-Rejected { & $restore -VerifyOnly } 'Missing directory'
    & $restore
    & $restore -VerifyOnly
    $tool = Join-Path $work $deps.zig.directory
    $bin = Join-Path $work "$($deps.ffmpeg.directory)/bin"
    [IO.File]::WriteAllText("$tool/zig.exe", 'edit')
    Assert-Rejected { & $restore } 'Dependency content mismatch'
    Assert-Rejected { & "$work/Build-Mirror.ps1" -RebuildNative -RunTests -OnlineRestore } 'Dependency content mismatch'
    foreach ($script in @('build-native','build-session-compat','build-audio-native'))
    {
        Assert-Rejected { & "$work/$script.ps1" } 'Dependency content mismatch'
    }
    [IO.File]::WriteAllText("$tool/zig.exe", 'test')
    [IO.File]::WriteAllText("$bin/extra.dll", 'extra')
    Assert-Rejected { & $restore -VerifyOnly } 'Unexpected dependency file'
    [IO.File]::Delete("$bin/extra.dll")
    if (!$IsWindows)
    {
        New-Item -ItemType SymbolicLink -Path "$bin/link" -Target "$bin/sample" | Out-Null
        Assert-Rejected { & $restore } 'Linked dependency path'
        [IO.File]::Delete("$bin/link")
    }
    [IO.File]::Delete("$bin/sample")
    Assert-Rejected { & $restore } 'Missing dependency file'
    [IO.File]::WriteAllText("$bin/sample", 'good')
    [IO.File]::WriteAllText("$bin/avcodec-62.dll", 'edit')
    Assert-Rejected { & $restore } 'Dependency content mismatch'
    [IO.File]::WriteAllText("$bin/avcodec-62.dll", 'good')
    foreach ($dll in @('native/Mirror.Native.dll','session-compat/Mirror.SessionCompat.dll',
        'audio-codec/runtime/Mirror.AudioNative.dll','audio-codec/runtime/avcodec-62.dll'))
    {
        $path = Join-Path $work "artifacts/$dll"
        [void][IO.Directory]::CreateDirectory([IO.Path]::GetDirectoryName($path))
        [IO.File]::WriteAllText($path, 'edit')
    }
    Assert-Rejected { & "$work/Build-Mirror.ps1" -RunTests } 'FFmpeg runtime mismatch'
    [IO.File]::AppendAllText($archive, 'edit')
    Assert-Rejected { & $restore } 'Checksum mismatch'
    Write-Output 'PASS: dependency restore and build cache validation'
}
finally
{
    if ([IO.Directory]::Exists($work)) { [IO.Directory]::Delete($work, $true) }
}
