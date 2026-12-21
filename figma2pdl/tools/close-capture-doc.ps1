param([string]$Root)
Add-Type -Path (Join-Path $Root 'bin\Interop.GRAFEXELib.dll')
Add-Type -Path (Join-Path $Root 'bin\Figma2Pdl.dll')
$sess = New-Object Figma2Pdl.WinccSession($null, $false)
$app = $sess.App
foreach($d in @($app.Documents)){ if($d.Name -like '1-*'){ $target=$d } }
if(-not $target){ 'no open picture'; return }
'found ' + $target.Name + ' path=' + $target.Path + ' modified=' + $target.Modified
$names=@(); foreach($o in $target.HMIObjects){ if($o.ObjectName.value -like '__F2P_*'){ $names += $o.ObjectName.value } }; 'temporary markers in open doc: ' + ($names -join ',')
try { $target.Close(); 'Close(): ok' } catch { 'Close() failed: ' + $_.Exception.Message }
$still=$false; foreach($d in @($app.Documents)){ if($d.Name -like '1-*'){ $still=$true; $target=$d } }
if($still){
  foreach($n in $names){ try { $target.HMIObjects.Item($n).Delete() } catch { 'delete ' + $n + ' failed: ' + $_.Exception.Message } }
  try { $target.Close(); 'Close() after removing markers: ok' } catch { 'Close() after removing markers failed: ' + $_.Exception.Message }
}
$app.Visible = $false
'docs now: ' + (($app.Documents | ForEach-Object { $_.Name }) -join ', ') + ' ; Visible=' + $app.Visible