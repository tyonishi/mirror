param(
    [switch]$RebuildNative,
    [switch]$RunTests,
    [switch]$OnlineRestore,
    [switch]$HeadlessTests,
    [string]$OutputDirectory
)
$ErrorActionPreference = 'Stop'
$root=$PSScriptRoot
if(!$OutputDirectory){$OutputDirectory=Join-Path $root "artifacts/normal"}
Push-Location $root
try
{
    # 復元済みでも、ツールやライブラリを使用する前に再検証する。
    & "$root/scripts/Restore-Dependencies.ps1" -VerifyOnly
    $ffmpeg = (Get-Content -LiteralPath "$root/scripts/dependencies.json" -Raw | ConvertFrom-Json -AsHashtable).ffmpeg
    $ffBin = Join-Path $root "$($ffmpeg.directory)/bin"
    if($RebuildNative -or !(Test-Path 'artifacts/native/Mirror.Native.dll')) { & .\build-native.ps1 }
    if($RebuildNative -or !(Test-Path 'artifacts/session-compat/Mirror.SessionCompat.dll')) { & .\build-session-compat.ps1 }
    if($RebuildNative -or !(Test-Path 'artifacts/audio-codec/runtime/Mirror.AudioNative.dll')) { & .\build-audio-native.ps1 }

    # 再コンパイルを省略する場合も、配布元の DLL と実際の参照先を照合する。
    $runtime = Join-Path $root 'artifacts/audio-codec/runtime'
    foreach ($dll in @('avcodec-62.dll','avutil-60.dll','swresample-6.dll'))
    {
        $sourceHash = (Get-FileHash -LiteralPath "$ffBin/$dll" -Algorithm SHA256).Hash
        if ((Get-FileHash -LiteralPath "$runtime/$dll" -Algorithm SHA256).Hash -ne $sourceHash)
        {
            throw "FFmpeg runtime mismatch: $dll. Rebuild with -RebuildNative."
        }
    }

    if ($OnlineRestore)
    {
        $sources = @('https://api.nuget.org/v3/index.json')
    }
    else
    {
        $sources = @((Join-Path $env:USERPROFILE '.nuget/packages'), (Join-Path $root 'artifacts/nuget')) |
            Where-Object { Test-Path -LiteralPath $_ }
    }
    if(!$sources) { throw 'NuGet package sources unavailable. Use -OnlineRestore or prepare verified packages.' }
    $restoreSource=$sources -join ';'
    $buildOptions=@('-c','Release','--nologo',"-p:RestoreSources=$restoreSource","-p:RestoreLockedMode=true")
    if(!$OnlineRestore) { $buildOptions += '-p:NuGetAudit=false' }

    if($RunTests)
    {
        dotnet build .\tests\Mirror.Tests\Mirror.Tests.csproj @buildOptions -o "$root/artifacts/normal-tests"
        if($LASTEXITCODE -ne 0){throw 'Regression build failed.'}
        $test=Join-Path $root 'artifacts/normal-tests/Mirror.Tests.exe'
        $fixture=Join-Path $root 'artifacts/audio-codec/test-signal.aac'
        & "$ffBin/ffmpeg.exe" -hide_banner -loglevel error -y -f lavfi -i 'sine=frequency=997:sample_rate=44100:duration=0.2' -ac 2 -c:a aac -b:a 96k -f adts $fixture
        if($LASTEXITCODE -ne 0){throw 'Synthetic audio fixture failed.'}
        & $test --self-test
        if($LASTEXITCODE -ne 0){throw 'Network/pairing regression failed.'}
        & $test --session-self-test "$root/artifacts/session-compat/Mirror.SessionCompat.dll"
        if($LASTEXITCODE -ne 0){throw 'Session regression failed.'}
        & $test --audio-self-test $fixture
        if($LASTEXITCODE -ne 0){throw 'Audio regression failed.'}
        & $test --screenshot-self-test
        if($LASTEXITCODE -ne 0){throw 'Screenshot regression failed.'}
        if (!$HeadlessTests)
        {
            & $test --decoder-self-test
            if($LASTEXITCODE -ne 0){throw 'Video regression failed.'}
        }
        else { Write-Output 'Headless build: desktop Media Foundation pixel tests require a Windows client host.' }
    }
    dotnet build .\src\Mirror.Desktop\Mirror.Desktop.csproj @buildOptions -o $OutputDirectory
    if($LASTEXITCODE -ne 0){throw 'Mirror build failed.'}
}
finally { Pop-Location }