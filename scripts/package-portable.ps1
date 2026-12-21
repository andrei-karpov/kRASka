# Archives contain only the executable and the portable guide, never a workspace.
[CmdletBinding()]
param(
    [Parameter(Mandatory)][ValidateSet('win-x64','linux-x64')][string]$Platform,
    [Parameter(Mandatory)][string]$Binary,
    [Parameter(Mandatory)][string]$Output
)
$ErrorActionPreference = 'Stop'
$root = Split-Path $PSScriptRoot -Parent
$config = Get-Content -LiteralPath (Join-Path $root 'rust/src-tauri/tauri.conf.json') -Raw | ConvertFrom-Json
$version = $config.version
if ($version -notmatch '^\d+\.\d+\.\d+([-+][a-zA-Z0-9.-]+)?$') { throw 'Invalid application version.' }
$win = $Platform -eq 'win-x64'
$app = if ($win) { 'kRASka.exe' } else { 'kRASka' }
$suffix = if ($win) { 'zip' } else { 'tar.gz' }
$entries = [ordered]@{
    $app = (Get-Item -LiteralPath $Binary).FullName
    'README.md' = (Get-Item -LiteralPath (Join-Path $root 'rust/portable/README.md')).FullName
}
$dir = New-Item -ItemType Directory -Force -Path $Output
$archive = Join-Path $dir.FullName "kRASka-$version-$Platform.$suffix"
$temp = Join-Path $dir.FullName ([IO.Path]::GetRandomFileName())
try {
    if ($win) {
        $zip = [IO.Compression.ZipFile]::Open($temp, [IO.Compression.ZipArchiveMode]::Create)
        try {
            foreach ($file in $entries.GetEnumerator()) {
                [void][IO.Compression.ZipFileExtensions]::CreateEntryFromFile(
                    $zip, $file.Value, $file.Key, [IO.Compression.CompressionLevel]::Optimal)
            }
        } finally { $zip.Dispose() }
    } else {
        $stream = [IO.File]::Open($temp, [IO.FileMode]::CreateNew)
        try {
            $gzip = [IO.Compression.GZipStream]::new($stream, [IO.Compression.CompressionLevel]::Optimal, $true)
            try {
                $tar = [System.Formats.Tar.TarWriter]::new($gzip, [System.Formats.Tar.TarEntryFormat]::Ustar, $true)
                try {
                    foreach ($file in $entries.GetEnumerator()) {
                        $entry = [System.Formats.Tar.UstarTarEntry]::new([System.Formats.Tar.TarEntryType]::RegularFile, $file.Key)
                        $entry.Mode = if ($file.Key -eq $app) { 493 } else { 420 } # 0755 / 0644
                        $entry.DataStream = [IO.File]::OpenRead($file.Value)
                        try { $tar.WriteEntry($entry) } finally { $entry.DataStream.Dispose() }
                    }
                } finally { $tar.Dispose() }
            } finally { $gzip.Dispose() }
        } finally { $stream.Dispose() }
    }
    [IO.File]::Move($temp, $archive, $true)
    Get-FileHash -LiteralPath $archive -Algorithm SHA256
} finally {
    if ([IO.File]::Exists($temp)) { [IO.File]::Delete($temp) }
}
