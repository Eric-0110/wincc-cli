param([string]$Root,[string]$Pdl,[string]$Prefix,[switch]$Full)
Add-Type -Path (Join-Path $Root 'bin\Interop.GRAFEXELib.dll')
Add-Type -Path (Join-Path $Root 'bin\Figma2Pdl.dll')
try { [Figma2Pdl.Inspect]::Scripts($Pdl, $Prefix, $Full.IsPresent) } catch { $e=$_.Exception; while($e.InnerException){ $e=$e.InnerException }; 'ERROR: ' + $e.Message; exit 1 }