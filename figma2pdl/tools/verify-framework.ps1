param([string]$Root, [string]$Gracs = $env:WINCC_GRACS)
$ErrorActionPreference='Stop'
Add-Type -Path (Join-Path $Root 'bin\Interop.GRAFEXELib.dll')
Add-Type -Path (Join-Path $Root 'bin\Figma2Pdl.dll')
Add-Type -AssemblyName System.Drawing
$fw = Join-Path $Root 'work\framework'
if (-not $Gracs) { throw 'pass -Gracs <project>\GraCS or set WINCC_GRACS' }
$gracs = $Gracs
'main capture: ' + [Figma2Pdl.PdlWriter]::Capture((Join-Path $gracs 'Start.Pdl'), (Join-Path $fw 'main.png'), 1920, 1080)
$pages = @(@('A-Overview','<fileKey>_820-2118'),@('A-Parameters','<fileKey>_820-2903'),@('B-Overview','<fileKey>_820-2509'))
foreach($pg in $pages){
  $main = [System.Drawing.Bitmap]::FromFile((Join-Path $fw 'main.png')); $cont = [System.Drawing.Bitmap]::FromFile((Join-Path $fw ($pg[0] + '.png')))
  $out = New-Object System.Drawing.Bitmap 1920,1080; $g = [System.Drawing.Graphics]::FromImage($out); $g.DrawImage($main,0,0,1920,1080); $g.DrawImage($cont,(New-Object System.Drawing.Rectangle 140,140,$cont.Width,$cont.Height)); $g.Dispose(); $main.Dispose(); $cont.Dispose()
  $comp = Join-Path $fw ($pg[0] + '.composite.png'); $out.Save($comp,[System.Drawing.Imaging.ImageFormat]::Png); $out.Dispose()
  $res = [Figma2Pdl.Compare]::Run((Join-Path $Root ('work\' + $pg[1] + '\figma.png')), $comp, (Join-Path $fw ($pg[0] + '.diff.png')), (Join-Path $fw ($pg[0] + '.compare.png')))
  '{0}: composite vs Figma {1} % (mean diff {2})' -f $pg[0], $res.Similarity, $res.MeanAbsDiff
}