param([string]$Root,[string]$Pdl)
Add-Type -Path (Join-Path $Root 'bin\Interop.GRAFEXELib.dll')
Add-Type -Path (Join-Path $Root 'bin\Figma2Pdl.dll')
$sess = New-Object Figma2Pdl.WinccSession($null, $true)
try {
  $d = $sess.App.Documents.Open($Pdl, [GRAFEXELib.HMIOpenDocumentType]::hmiOpenDocumentTypeInvisible)
  try {
    $total = $d.HMIObjects.Count; $markers = 0; $types = @{}
    foreach($o in $d.HMIObjects){ $n = [string]$o.ObjectName.value; if($n -like '__F2P*'){ $markers++ }; $t = [string]$o.Type; $types[$t] = 1 + [int]$types[$t] }
    'objects=' + $total + ' temporary markers=' + $markers + ' modified=' + $d.Modified
    ($types.GetEnumerator() | Sort-Object Name | ForEach-Object { $_.Name + '=' + $_.Value }) -join ', '
    'size=' + [Figma2Pdl.Props]::Get($d,'Width') + 'x' + [Figma2Pdl.Props]::Get($d,'Height') + ' back=0x' + ([int][Figma2Pdl.Props]::Get($d,'BackColor')).ToString('X6')
  } finally { $d.Close() }
} finally { $sess.Dispose() }
'docs after: ' + (($sess.App.Documents | ForEach-Object { $_.Name }) -join ', ') + ' ; Visible=' + $sess.App.Visible