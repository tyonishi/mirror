param(
    [ValidateSet('zig','ffmpeg')]
    [string[]]$Name = @('zig','ffmpeg'),
    [switch]$VerifyOnly
)
$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
$deps = Get-Content -LiteralPath (Join-Path $PSScriptRoot 'dependencies.json') -Raw | ConvertFrom-Json -AsHashtable

function Assert-NoLink([string]$Path)
{
    if ([IO.File]::GetAttributes($Path) -band [IO.FileAttributes]::ReparsePoint)
    {
        throw "Linked dependency path rejected: $Path"
    }
}

function Assert-DependencyTree([IO.Compression.ZipArchive]$Zip, [string]$Directory)
{
    # ZIP を唯一の照合元にする。キャッシュ内のハッシュ一覧や更新日時は信用しない。
    $prefix = [IO.Path]::GetFileName($Directory) + '/'
    $files = [Collections.Generic.Dictionary[string,IO.Compression.ZipArchiveEntry]]::new([StringComparer]::Ordinal)
    foreach ($entry in $Zip.Entries)
    {
        $key = $entry.FullName.Replace('\','/')
        if (!$key.StartsWith($prefix, [StringComparison]::Ordinal)) { throw "Unexpected archive layout: $key" }
        if (!$key.EndsWith('/')) { $files.Add($key.Substring($prefix.Length), $entry) }
    }
    if (!$files.Count) { throw "Empty dependency archive: $Directory" }

    $pending = [Collections.Generic.Stack[string]]::new()
    $pending.Push($Directory)
    $sha = [Security.Cryptography.SHA256]::Create()
    try
    {
        while ($pending.Count)
        {
            foreach ($path in [IO.Directory]::EnumerateFileSystemEntries($pending.Pop()))
            {
                Assert-NoLink $path
                if ([IO.Directory]::Exists($path))
                {
                    $pending.Push($path)
                    continue
                }
                $key = [IO.Path]::GetRelativePath($Directory, $path).Replace([IO.Path]::DirectorySeparatorChar, [char]'/')
                if (!$files.ContainsKey($key)) { throw "Unexpected dependency file: $key" }
                $entry = $files[$key]
                $inputFile = [IO.File]::OpenRead($path)
                try
                {
                    if ($inputFile.Length -ne $entry.Length) { throw "Dependency length mismatch: $key" }
                    $actual = [Convert]::ToBase64String($sha.ComputeHash($inputFile))
                }
                finally { $inputFile.Dispose() }
                $original = $entry.Open()
                try { $expected = [Convert]::ToBase64String($sha.ComputeHash($original)) }
                finally { $original.Dispose() }
                if ($actual -cne $expected) { throw "Dependency content mismatch: $key" }
                [void]$files.Remove($key)
            }
        }
        if ($files.Count) { throw "Missing dependency file: $($files.Keys | Select-Object -First 1)" }
    }
    finally { $sha.Dispose() }
}

foreach ($id in $Name)
{
    $dep = $deps[$id]
    $archive = Join-Path $root $dep.archive
    $directory = Join-Path $root $dep.directory
    $base = Split-Path -Parent $archive
    foreach ($parent in @((Join-Path $root 'artifacts'), $base))
    {
        if (![IO.Directory]::Exists($parent))
        {
            if ($VerifyOnly) { throw "Missing archive for $id. Run scripts/Restore-Dependencies.ps1." }
            [void][IO.Directory]::CreateDirectory($parent)
        }
        Assert-NoLink $parent
    }
    if (![IO.File]::Exists($archive))
    {
        if ($VerifyOnly) { throw "Missing archive for $id. Run scripts/Restore-Dependencies.ps1." }
        $temporary = Join-Path $base ([IO.Path]::GetRandomFileName())
        try
        {
            Invoke-WebRequest -Uri $dep.url -OutFile $temporary
            if ((Get-FileHash -LiteralPath $temporary -Algorithm SHA256).Hash -ne $dep.sha256)
            {
                throw "Checksum mismatch for $id."
            }
            [IO.File]::Move($temporary, $archive)
        }
        finally { [IO.File]::Delete($temporary) }
    }

    # FFmpeg のコピー先もリンク経由で別の場所へ書き込まない。
    if ($id -eq 'ffmpeg')
    {
        $runtime = Join-Path $base 'runtime'
        if (Test-Path -LiteralPath $runtime)
        {
            Assert-NoLink $runtime
            foreach ($file in [IO.Directory]::EnumerateFileSystemEntries($runtime)) { Assert-NoLink $file }
        }
    }
    Assert-NoLink $archive
    # ハッシュ確認から展開・照合まで、同じファイルハンドルを使用する。
    $stream = [IO.File]::OpenRead($archive)
    try
    {
        if ((Get-FileHash -InputStream $stream -Algorithm SHA256).Hash -ne $dep.sha256)
        {
            throw "Checksum mismatch for $id. Remove the invalid archive and retry."
        }
        $stream.Position = 0
        $zip = [IO.Compression.ZipArchive]::new($stream, [IO.Compression.ZipArchiveMode]::Read, $true)
        try
        {
            if (![IO.Directory]::Exists($directory))
            {
                if ($VerifyOnly) { throw "Missing directory for $id. Run scripts/Restore-Dependencies.ps1." }
                $stage = Join-Path $base ([IO.Path]::GetRandomFileName())
                try
                {
                    [IO.Compression.ZipFileExtensions]::ExtractToDirectory($zip, $stage)
                    $expanded = Join-Path $stage ([IO.Path]::GetFileName($directory))
                    Assert-DependencyTree $zip $expanded
                    [IO.Directory]::Move($expanded, $directory)
                }
                finally
                {
                    if ([IO.Directory]::Exists($stage)) { [IO.Directory]::Delete($stage, $true) }
                }
            }
            else
            {
                Assert-NoLink $directory
                Assert-DependencyTree $zip $directory
            }
        }
        finally { $zip.Dispose() }
    }
    finally { $stream.Dispose() }
    Write-Output "Verified $id $($dep.version)"
}
