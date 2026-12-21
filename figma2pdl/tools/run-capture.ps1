param([string]$Root,[string]$Pdl,[string]$Png,[int]$W,[int]$H,[string]$Figma)
$ErrorActionPreference='Stop'
Add-Type -Path (Join-Path $Root 'bin\Interop.GRAFEXELib.dll')
Add-Type -Path (Join-Path $Root 'bin\Figma2Pdl.dll')
try {
  [Figma2Pdl.PdlWriter]::Capture($Pdl,$Png,$W,$H)
  if ($Figma) { $d=Split-Path $Png; $res=[Figma2Pdl.Compare]::Run($Figma,$Png,(Join-Path $d 'diff.png'),(Join-Path $d 'compare.png')); 'similarity {0} %, mean diff {1}' -f $res.Similarity,$res.MeanAbsDiff }
} catch { $e=$_.Exception; while($e.InnerException){ $e=$e.InnerException }; 'ERROR: ' + $e.Message; exit 1 }