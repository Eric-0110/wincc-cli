param([switch]$Quiet)
# Builds cli-anything-wincc (x86: WinCC configuration ASOs are 32-bit in-process COM; Graphics Designer needs STA).
# Needs: WinCC (V8.1 tested) on this PC for the Interop DLLs, and the .NET Framework 4 compiler (part of Windows).
$ErrorActionPreference = 'Stop'
$root = $PSScriptRoot
$csc  = Join-Path $env:WINDIR 'Microsoft.NET\Framework\v4.0.30319\csc.exe'

function WinccBin {
  if ($env:WINCC_BIN) { return $env:WINCC_BIN }
  foreach ($k in 'HKLM:\SOFTWARE\WOW6432Node\Siemens\WinCC\Setup', 'HKLM:\SOFTWARE\Siemens\WinCC\Setup') {
    $p = (Get-ItemProperty -Path $k -ErrorAction SilentlyContinue).Inst_Path
    if ($p -and (Test-Path -LiteralPath (Join-Path $p 'bin\Interop.GRAFEXELib.dll'))) { return (Join-Path $p 'bin') }
  }
  throw 'WinCC not found (registry Siemens\WinCC\Setup Inst_Path); set WINCC_BIN to the WinCC bin folder'
}
$wincc = WinccBin
$bin = Join-Path $root 'bin'
New-Item -ItemType Directory -Force -Path $bin | Out-Null

$interops = 'Interop.GRAFEXELib.dll', 'Interop.CCProjectMgrLib.dll', 'Interop.CCTEXTASOLib.dll', 'Interop.CCTEXTTRANSMUTERASOLib.dll', 'Interop.CCDMASOLib.dll', 'Interop.CCALARMASOLib.dll', 'Interop.CCUSERADMINASOLib.dll'
foreach ($n in $interops) { Copy-Item -LiteralPath (Join-Path $wincc $n) -Destination $bin -Force }


# Interop assemblies for type libraries Siemens ships without one (no tlbimp on most PCs): tools\com-survey\TlbImp.cs exports them.
#   HMIGenObjects.dll      -> project automation (tags, tag logging, alarms, texts, languages)
#   CCVBScriptingHost.exe  -> VBScript host (compile / run Global Script VBS code)
$tlbExe = Join-Path $bin 'TlbImp.exe'
$tlbSrc = Join-Path $root 'tools\com-survey\TlbImp.cs'
if (-not (Test-Path -LiteralPath $tlbExe) -or (Get-Item -LiteralPath $tlbSrc).LastWriteTime -gt (Get-Item -LiteralPath $tlbExe).LastWriteTime) {
  & $csc /nologo /platform:x86 "/out:$tlbExe" $tlbSrc
  if ($LASTEXITCODE -ne 0) { throw 'TlbImp compilation failed' }
}
foreach ($pair in @(@('HMIGenObjects.dll', 'Interop.HMIGenObjects.dll'), @('CCVBScriptingHost.exe', 'Interop.CCVBScriptingHost.dll'))) {
  $outDll = Join-Path $bin $pair[1]
  $srcFile = Join-Path $wincc $pair[0]
  if (-not (Test-Path -LiteralPath $srcFile)) { throw "not found: $srcFile" }
  if (-not (Test-Path -LiteralPath $outDll) -or (Get-Item -LiteralPath $srcFile).LastWriteTime -gt (Get-Item -LiteralPath $outDll).LastWriteTime) {
    Push-Location $bin
    try { & $tlbExe $srcFile $outDll | Out-Null } finally { Pop-Location }
    if (-not (Test-Path -LiteralPath $outDll)) { throw "type library export failed: $srcFile" }
  }
}
& (Join-Path $root 'tools\gen-vba-source.ps1')   # src\utils\vba\helper.vba -> VbaSource.cs (first: the figma2pdl DLL is built from it too)
# figma2pdl backend (Figma -> PDL, Graphics Designer capture) lives in .\figma2pdl
& (Join-Path $root 'figma2pdl\build.ps1') -Quiet -WinccBin $wincc
Copy-Item -LiteralPath (Join-Path $root 'figma2pdl\bin\Figma2Pdl.dll') -Destination $bin -Force
$sources = @(Get-ChildItem -LiteralPath (Join-Path $root 'src') -Filter *.cs -Recurse | ForEach-Object { $_.FullName })
if ($sources.Count -eq 0) { throw 'no *.cs files in src' }
$out = Join-Path $bin 'cli-anything-wincc.exe'
$refs = @(($interops + 'Figma2Pdl.dll', 'Interop.HMIGenObjects.dll', 'Interop.CCVBScriptingHost.dll') | ForEach-Object { '/r:' + (Join-Path $bin $_) })
$refs += '/r:System.Data.dll', '/r:System.Drawing.dll', '/r:System.Web.Extensions.dll', '/r:System.Core.dll', '/r:System.Security.dll', '/r:System.Windows.Forms.dll'

& $csc /nologo /target:exe /platform:x86 /optimize+ /debug:pdbonly /nowarn:1591 "/out:$out" $refs $sources
if ($LASTEXITCODE -ne 0) { throw 'compilation failed' }
if (-not $Quiet) { 'Built ' + $out + '  (' + $sources.Count + ' source files, WinCC ' + $wincc + ')' }