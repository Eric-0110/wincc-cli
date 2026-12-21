# Packs the CLI (program, configs, assets, docs, skill, source, tests, tools) into dist\cli-anything-wincc-<version>.zip.
# work\ and backups\ are not included. The target machine needs WinCC V8.1 and the figma2pdl folder (see configs\project.json).
# Entries are written one by one with '/' separators (Compress-Archive in PowerShell 5 writes '\').
$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName System.IO.Compression, System.IO.Compression.FileSystem
$root = Split-Path $PSScriptRoot -Parent
$ver = ((& (Join-Path $root 'bin\cli-anything-wincc.exe') --version) -split ' ')[-1].Trim()
$dist = Join-Path $root 'dist'
New-Item -ItemType Directory -Force -Path $dist | Out-Null
$zip = Join-Path $dist "cli-anything-wincc-$ver.zip"
if (Test-Path -LiteralPath $zip) { Remove-Item -LiteralPath $zip }
$files = foreach ($name in 'wincc.cmd', 'cli-anything-wincc.cmd', 'build.ps1', 'README.md', 'AGENTS.md', 'WINCC.md', 'LICENSE', 'bin', 'docs', 'skills', 'src', 'templates', 'tools', 'figma2pdl\figma2pdl.ps1', 'figma2pdl\README.md', 'figma2pdl\bin', 'figma2pdl\tools') {
  $p = Join-Path $root $name
  if (Test-Path -LiteralPath $p -PathType Leaf) { Get-Item -LiteralPath $p }
  elseif (Test-Path -LiteralPath $p) { Get-ChildItem -LiteralPath $p -Recurse -File }
}
$archive = [IO.Compression.ZipFile]::Open($zip, [IO.Compression.ZipArchiveMode]::Create)
try {
  foreach ($f in $files) {
    $entry = $f.FullName.Substring($root.Length + 1).Replace('\', '/')
    [void][IO.Compression.ZipFileExtensions]::CreateEntryFromFile($archive, $f.FullName, $entry, [IO.Compression.CompressionLevel]::Optimal)
  }
} finally { $archive.Dispose() }
'{0}  ({1:N0} bytes, {2} files)' -f $zip, (Get-Item -LiteralPath $zip).Length, @($files).Count
