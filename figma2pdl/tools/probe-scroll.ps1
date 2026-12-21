param([string]$Root,[string]$Pdl)
$ErrorActionPreference='Stop'
Add-Type -Path (Join-Path $Root 'bin\Interop.GRAFEXELib.dll')
Add-Type -Path (Join-Path $Root 'bin\Figma2Pdl.dll')
[Figma2Pdl.ScreenCapture]::EnsureDpiAware() | Out-Null
$sess = New-Object Figma2Pdl.WinccSession($null, $false)
$app = $sess.App
$was = $app.Visible
$d = $app.Documents.Open($Pdl, [GRAFEXELib.HMIOpenDocumentType]::hmiOpenDocumentTypeVisible)
try {
  $a = $d.HMIObjects.AddHMIObject('__F2P_MarkTL','HMIRectangle'); $b = $d.HMIObjects.AddHMIObject('__F2P_MarkBR','HMIRectangle')
  foreach($m in @($a,$b)){ [Figma2Pdl.Props]::Set($m,'Width',4); [Figma2Pdl.Props]::Set($m,'Height',4); [Figma2Pdl.Props]::Set($m,'BackColor',0xFF00FF); [Figma2Pdl.Props]::Set($m,'BorderWidth',0); [Figma2Pdl.Props]::TrySet($m,'GlobalColorScheme',$false) | Out-Null }
  [Figma2Pdl.Props]::Set($a,'Left',0); [Figma2Pdl.Props]::Set($a,'Top',0); [Figma2Pdl.Props]::Set($b,'Left',1916); [Figma2Pdl.Props]::Set($b,'Top',1076)
  $d.Selection.DeselectAll()
  $app.Visible = $true
  $v = $null; foreach($x in $d.Views){ $v = $x; break }
  $v.Activate(); $v.Zoom = 100
  'view geometry: L={0} T={1} W={2} H={3} state={4}' -f $v.Left,$v.Top,$v.Width,$v.Height,$v.WindowState
  foreach($sp in @(@(0,0),@(0,200),@(0,400),@(300,400),@(0,1000))){
    $v.ScrollPosX = $sp[0]; $v.ScrollPosY = $sp[1]; Start-Sleep -Milliseconds 2500
    $shot = [Figma2Pdl.ScreenCapture]::CaptureWindow([Figma2Pdl.ScreenCapture]::DesignerWindow())
    $cnt = 0; $box = [Figma2Pdl.ScreenCapture]::FindMarkers($shot, [ref]$cnt); $shot.Dispose()
    'set scroll ({0},{1}) -> read ({2},{3}); magenta={4} box={5}' -f $sp[0],$sp[1],$v.ScrollPosX,$v.ScrollPosY,$cnt,$box
  }
} finally { $d.Close(); $app.Visible = $was; $sess.Dispose() }