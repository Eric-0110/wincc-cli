param([string]$Root,[string]$Pdl)
Add-Type -Path (Join-Path $Root 'bin\Interop.GRAFEXELib.dll')
Add-Type -Path (Join-Path $Root 'bin\Figma2Pdl.dll')
[Figma2Pdl.PdlWriter]::OpenInDesigner($Pdl)
'opened ' + $Pdl