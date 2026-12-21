param([string]$Root)
Add-Type -Path (Join-Path $Root 'bin\Interop.GRAFEXELib.dll'); Add-Type -Path (Join-Path $Root 'bin\Figma2Pdl.dll')
$j=Join-Path $Root 'work\selftest'
$res=[Figma2Pdl.Compare]::Run("$j\wincc.png","$j\wincc.png","$j\diff-selfcheck.png","$j\compare-selfcheck.png")
'identical images -> similarity {0} %, mean diff {1}' -f $res.Similarity,$res.MeanAbsDiff