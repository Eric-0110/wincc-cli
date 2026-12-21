param([string]$Root,[string]$Out)
$ErrorActionPreference='Stop'
Add-Type -Path (Join-Path $Root 'bin\Interop.GRAFEXELib.dll')
Add-Type -Path (Join-Path $Root 'bin\Figma2Pdl.dll')
try { [Figma2Pdl.Calibrate]::TextPadding($Out) } catch { $e=$_.Exception; while($e.InnerException){ $e=$e.InnerException }; 'ERROR: ' + $e.GetType().FullName + ': ' + $e.Message; $e.StackTrace; exit 1 }