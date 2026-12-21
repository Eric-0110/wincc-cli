param([string]$OutDir)
$ErrorActionPreference='Stop'
$app = New-Object -ComObject Grafexe.Application
if(-not $app.IsConnectedToProject){ throw 'Designer not connected to a project' }
$report = [ordered]@{ version=$app.Version; project=$app.ProjectName; dataLanguage=$app.CurrentDataLanguage; openDocuments=@(); document=@(); objects=[ordered]@{}; failures=[ordered]@{} }
foreach($d in $app.Documents){ $report.openDocuments += ('{0} | hide={1} | modified={2}' -f $d.Name,$d.Hide,$d.Modified) }
function Dump($owner){
  $list=@()
  foreach($p in $owner.Properties){
    $v=$null; $vt=''; try { $v=$p.value; if($v -ne $null){ $vt=$v.GetType().Name } } catch { $vt='ERR' }
    $dyn=$false; try { $dyn=[bool]$p.IsDynamicable } catch {}
    $sv = if($v -eq $null){''} else { [string]$v }; if($sv.Length -gt 120){ $sv=$sv.Substring(0,120)+'...' }
    $list += [ordered]@{ n=$p.Name; d=$p.DisplayName; t=$vt; v=$sv; dyn=$dyn }
  }
  return ,$list
}
$doc = $app.Documents.Add(1)
try {
  $report.document = Dump $doc
  $types='HMIRectangle','HMIRoundRectangle','HMIEllipse','HMICircle','HMILine','HMIPolyLine','HMIPolygon','HMIStaticText','HMIGraphicObject','HMISVGObject','HMIStatusDisplay','HMIButton','HMIRoundButton','HMIIOField','HMIBarGraph','HMIPictureWindow','HMIEllipseArc','HMICircularArc','HMIEllipseSegment','HMIPieSegment','HMITubePolyline','HMIConnector','HMITextList','HMICheckBox','HMIOptionGroup','HMISlider','HMIMultiLineEdit','HMIListBox','HMIComboBox','HMIGroupDisplay','HMIApplicationWindow','HMIAdvancedAnalogDisplay','HMIAdvancedStateDisplay','HMI3DBarGraph'
  $i=0
  foreach($t in $types){
    $i++
    try { $o=$doc.HMIObjects.AddHMIObject(('Probe{0:D2}' -f $i), $t); $evs=@(); try { foreach($e in $o.Events){ $evs += [string]$e.EventName } } catch {}
      $report.objects[$t] = [ordered]@{ type=$o.Type; events=$evs; properties=(Dump $o) } }
    catch { $report.failures[$t] = $_.Exception.Message }
  }
} finally { $doc.Close() }
$json = $report | ConvertTo-Json -Depth 6
[IO.File]::WriteAllText((Join-Path $OutDir 'wincc81-object-inventory.json'), $json, (New-Object Text.UTF8Encoding($false)))
'OK types=' + $report.objects.Count + ' failures=' + $report.failures.Count
$report.openDocuments
foreach($k in $report.failures.Keys){ 'FAIL ' + $k + ': ' + $report.failures[$k] }
foreach($k in $report.objects.Keys){ '{0} -> type={1} props={2} events={3}' -f $k,$report.objects[$k].type,$report.objects[$k].properties.Count,($report.objects[$k].events -join ',') }

