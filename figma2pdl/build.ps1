param([switch]$Quiet, [string]$WinccBin)
$ErrorActionPreference = 'Stop'
$root = $PSScriptRoot
$csc = Join-Path $env:WINDIR 'Microsoft.NET\Framework\v4.0.30319\csc.exe'
if (-not $WinccBin) { $WinccBin = $env:WINCC_BIN }
if (-not $WinccBin) {
  foreach ($k in 'HKLM:\SOFTWARE\WOW6432Node\Siemens\WinCC\Setup', 'HKLM:\SOFTWARE\Siemens\WinCC\Setup') {
    $p = (Get-ItemProperty -Path $k -ErrorAction SilentlyContinue).Inst_Path
    if ($p -and (Test-Path -LiteralPath (Join-Path $p 'bin\Interop.GRAFEXELib.dll'))) { $WinccBin = Join-Path $p 'bin'; break }
  }
}
if (-not $WinccBin) { throw 'WinCC not found; pass -WinccBin or set WINCC_BIN' }
New-Item -ItemType Directory -Force (Join-Path $root 'bin') | Out-Null
Copy-Item -LiteralPath (Join-Path $WinccBin 'Interop.GRAFEXELib.dll') -Destination (Join-Path $root 'bin') -Force
$sources = Get-ChildItem (Join-Path $root 'src') -Filter *.cs | ForEach-Object { $_.FullName }
& $csc /nologo /target:library /platform:x86 /optimize+ /debug:pdbonly /nowarn:1591 "/out:$root\bin\Figma2Pdl.dll" "/r:$root\bin\Interop.GRAFEXELib.dll" /r:System.Drawing.dll /r:System.Core.dll /r:System.Web.Extensions.dll /r:Microsoft.CSharp.dll /r:System.Windows.Forms.dll $sources
if ($LASTEXITCODE -ne 0) { throw 'Figma2Pdl compilation failed' }
if (-not $Quiet) { 'Built ' + (Join-Path $root 'bin\Figma2Pdl.dll') }