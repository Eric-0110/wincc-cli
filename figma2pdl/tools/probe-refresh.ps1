param([string]$Root,[string]$Pdl)
$ErrorActionPreference='Stop'
Add-Type -Path (Join-Path $Root 'bin\Interop.GRAFEXELib.dll')
Add-Type -Path (Join-Path $Root 'bin\Figma2Pdl.dll')
[Figma2Pdl.ScreenCapture]::EnsureDpiAware() | Out-Null
$sess = New-Object Figma2Pdl.WinccSession($null, $false)
$app = $sess.App
$was = $app.Visible
$d = $app.Documents.Open($Pdl, [GRAFEXELib.HMIOpenDocumentType]::hmiOpenDocumentTypeVisible)
function Shot($label){ Start-Sleep -Milliseconds 2500; $shot = [Figma2Pdl.ScreenCapture]::CaptureWindow([Figma2Pdl.ScreenCapture]::DesignerWindow()); $cnt = 0; $box = [Figma2Pdl.ScreenCapture]::FindMarkers($shot, [ref]$cnt); $shot.Dispose(); '{0,-40} zoom={1} magenta={2} box={3}' -f $label,$v.Zoom,$cnt,$box }
try {
  $a = $d.HMIObjects.AddHMIObject('__F2P_MarkTL','HMIRectangle'); $b = $d.HMIObjects.AddHMIObject('__F2P_MarkBR','HMIRectangle')
  foreach($m in @($a,$b)){ [Figma2Pdl.Props]::Set($m,'Width',4); [Figma2Pdl.Props]::Set($m,'Height',4); [Figma2Pdl.Props]::Set($m,'BackColor',0xFF00FF); [Figma2Pdl.Props]::Set($m,'BorderWidth',0); [Figma2Pdl.Props]::TrySet($m,'GlobalColorScheme',$false) | Out-Null }
  [Figma2Pdl.Props]::Set($a,'Left',0); [Figma2Pdl.Props]::Set($a,'Top',0); [Figma2Pdl.Props]::Set($b,'Left',1916); [Figma2Pdl.Props]::Set($b,'Top',1076)
  $d.Selection.DeselectAll()
  $app.Visible = $true
  $v = $null; foreach($x in $d.Views){ $v = $x; break }
  $v.Activate()
  Shot 'as opened'
  $v.Zoom = 25; Shot 'zoom 25'
  $v.Zoom = 100; Shot 'zoom 25 -> 100 (reproduce offset)'
  $ok = $d.Refresh(0, 0, 1920, 1080, 1.0, $true); Shot ('Refresh(0,0,1920,1080,1.0,true)=' + $ok)
  $v.Zoom = 25; $v.Zoom = 100
  $ok = $d.Refresh(0, 0, 1920, 1080, 100, $true); Shot ('Refresh(...,100,true)=' + $ok)
  $v.Zoom = 25; $v.Zoom = 100
  $ok = $d.Refresh(0, 0, 10, 10, 1.0, $true); Shot ('Refresh(0,0,10,10,1.0,true)=' + $ok)
} finally { $d.Close(); $app.Visible = $was; $sess.Dispose() }