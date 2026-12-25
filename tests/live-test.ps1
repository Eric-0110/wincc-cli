# Live test against a real WinCC project. NEEDS WinCC, creates and deletes objects: use a scratch project (project create ...), never a real one.
#   powershell -NoProfile -ExecutionPolicy Bypass -File tests\live-test.ps1 -Project C:\...\Scratch [-Runtime]
# -Runtime also activates the project: Global Script VBS module + action run in the Runtime (needs ~2 minutes).
param([Parameter(Mandatory = $true)][string]$Project, [switch]$Runtime)
$ErrorActionPreference = 'Stop'
$root = Split-Path $PSScriptRoot -Parent
$cli = Join-Path $root 'bin\cli-anything-wincc.exe'
if (-not (Test-Path -LiteralPath $cli)) { throw 'not built: run build.ps1' }
if ($Project -match 'SiMei') { throw 'refusing to run on a project called SiMei: use a scratch project' }
$script:fail = 0
function J([string[]]$a) { $o = & $cli --json --project $Project @a 2>&1; [pscustomobject]@{ Code = $LASTEXITCODE; J = ((@($o) | Where-Object { $_ -match '^\s*\{' } | Select-Object -Last 1) | ConvertFrom-Json) } }
function Check([string]$what, [scriptblock]$t) { try { & $t; Write-Host "PASS $what" } catch { $script:fail++; Write-Host "FAIL $what :: $($_.Exception.Message)" } }
function Assert($c, [string]$m) { if (-not $c) { throw $m } }
function Ok($r, $what) { Assert ($r.Code -eq 0) ("$what : exit $($r.Code) " + $r.J.error.message) }
$tmp = Join-Path $env:TEMP ('wincc-live-' + [guid]::NewGuid().ToString('N').Substring(0, 8)); New-Item -ItemType Directory -Force $tmp | Out-Null

$r = J @('project', 'status'); Assert ($r.J.data.project_open) "the project must be open in WinCC Explorer (project open --project $Project)"
if ($r.J.data.activated) { $x = J @('runtime', 'stop'); Ok $x 'runtime stop' }

Check 'project languages: add 1028, remove it again' {
  Ok (J @('project', 'language-add', '1028')) 'add'
  $l = (J @('project', 'languages')).J.data.languages; Assert (@($l | Where-Object { $_.id -eq 1028 }).Count -eq 1) 'language 1028 not listed'
  Assert ((J @('project', 'language-add', '1028')).J.data.result -eq 'exists') 'second add is not idempotent'
  Ok (J @('project', 'language-remove', '1028')) 'remove'
  $l = (J @('project', 'languages')).J.data.languages; Assert (@($l | Where-Object { $_.id -eq 1028 }).Count -eq 0) 'language 1028 still listed'
}
Check 'project startup: list, switch Alarm Logging on and off' {
  $l = (J @('project', 'startup')).J.data.start_list; Assert (@($l | Where-Object { $_.application -eq 'gscrt.exe' }).Count -eq 1) 'gscrt.exe not in the start list'
  Ok (J @('project', 'startup', 'alarm', 'on')) 'on'
  Assert ((@((J @('project', 'startup')).J.data.start_list | Where-Object { $_.application -eq 'msrt.exe' })[0]).on) 'msrt.exe not on'
  Ok (J @('project', 'startup', 'alarm', 'off')) 'off'
  Assert (-not (@((J @('project', 'startup')).J.data.start_list | Where-Object { $_.application -eq 'msrt.exe' })[0]).on) 'msrt.exe still on'
}
Check 'tag add / info / delete (several types, group created)' {
  Ok (J @('tag', 'add', 'LT_bool', '--type', 'bool', '--group', 'CliLive', '--comment', 'live')) 'bool'
  Ok (J @('tag', 'add', 'LT_i16', '--type', 'int16', '--group', 'CliLive', '--min', '0', '--max', '100', '--start', '7')) 'int16'
  $i = (J @('tag', 'info', 'LT_i16')).J.data; Assert ($i.min -eq '0' -and $i.max -eq '100' -and $i.start -eq '7' -and $i.group -eq 'CliLive') "info: $($i | ConvertTo-Json -Compress)"
  Assert ((J @('tag', 'add', 'LT_i16', '--type', 'int16')).J.data.result -eq 'exists') 'add is not idempotent'
}
Check 'alarm: classes, types, messages by command and by config; plan / apply / verify; delete' {
  Ok (J @('alarm', 'class-add', '2', '--lang', '2052=实机测试;1033=Live test')) 'class-add'
  Ok (J @('alarm', 'type-add', '2', '1', '--lang', '2052=报警;1033=Alarm')) 'type-add'
  Ok (J @('alarm', 'add', '990001', '--class', '2', '--type', '17', '--lang', '2052=压力过高;1033=Pressure high', '--tag', 'LT_bool', '--bit', '0')) 'add'
  $m = @((J @('alarm', 'list')).J.data.messages | Where-Object { $_.number -eq 990001 })[0]; Assert ($m.tag -eq 'LT_bool' -and $m.class -eq 2 -and $m.type -eq 17 -and $m.text -match '压力过高') "message: $($m | ConvertTo-Json -Compress)"
  $cfg = '{ "classes": [ { "number": 3, "text": { "2052": "安全", "1033": "Safety" }, "types": [ { "slot": 1, "text": { "2052": "急停", "1033": "E-Stop" } } ] } ], "messages": [ { "number": 990002, "class": 3, "slot": 1, "text": { "2052": "急停", "1033": "E-stop" }, "tag": "LT_bool", "bit": 1 }, { "number": 990001, "class": 2, "type": 17, "text": { "2052": "压力过高(改)", "1033": "Pressure high" }, "tag": "LT_bool", "bit": 0 } ] }'
  [IO.File]::WriteAllText((Join-Path $tmp 'alarm.json'), $cfg, (New-Object Text.UTF8Encoding($false)))
  $v = J @('alarm', 'verify', '--config', (Join-Path $tmp 'alarm.json')); Assert ($v.Code -eq 1 -and $v.J.data.differences.Count -ge 2) 'verify should find differences before apply'
  Ok (J @('alarm', 'apply', '--config', (Join-Path $tmp 'alarm.json'))) 'apply'
  Ok (J @('alarm', 'verify', '--config', (Join-Path $tmp 'alarm.json'))) 'verify after apply'
  Assert ((J @('alarm', 'apply', '--config', (Join-Path $tmp 'alarm.json'))).J.data.unchanged -eq 4) 'second apply is not idempotent'
  Assert ((J @('alarm', 'class-delete', '2')).Code -eq 1) 'class with messages must not be deleted'
  foreach ($n in 990001, 990002) { Ok (J @('alarm', 'delete', "$n")) "delete $n" }
  Ok (J @('alarm', 'type-delete', '2', '1')) 'type-delete'; Ok (J @('alarm', 'class-delete', '2')) 'class-delete 2'; Ok (J @('alarm', 'class-delete', '3')) 'class-delete 3'
  $l = (J @('alarm', 'list')).J.data; Assert (@($l.messages).Count -eq 0 -and @($l.classes).Count -eq 1) 'alarm objects left behind'
}
Check 'archive: trigger, archive, archive tags by config; plan / apply / verify; delete' {
  $cfg = '{ "triggers": [ { "name": "LT5s", "base": "sec", "factor": 5 } ], "archives": [ { "name": "LiveArc", "type": "process", "size": 500, "buffer": "disk", "tags": [ { "tag": "LT_i16", "trigger": "LT5s", "mode": "cyclic" }, { "tag": "LT_bool", "mode": "change", "binary": true } ] } ] }'
  [IO.File]::WriteAllText((Join-Path $tmp 'archive.json'), $cfg, (New-Object Text.UTF8Encoding($false)))
  $c = @('--config', (Join-Path $tmp 'archive.json'))
  Assert ((J (@('archive', 'plan') + $c)).J.data.would_do.Count -eq 4) 'plan should list 4 changes'
  Ok (J (@('archive', 'apply') + $c)) 'apply'; Ok (J (@('archive', 'verify') + $c)) 'verify'
  Assert ((J (@('archive', 'apply') + $c)).J.data.unchanged -eq 4) 'second apply is not idempotent'
  Assert ((J @('archive', 'trigger-delete', 'LT5s')).Code -eq 1) 'trigger in use must not be deleted'
  Ok (J @('archive', 'delete', 'LiveArc')) 'delete archive'; Ok (J @('archive', 'trigger-delete', 'LT5s')) 'delete trigger'
  $l = (J @('archive', 'list')).J.data; Assert (@($l.archives).Count -eq 0 -and @($l.tags).Count -eq 0) 'archive objects left behind'
}
Check 'user add / remove' {
  Ok (J @('user', 'add', 'livetest', '--description', 'live test')) 'add'
  Assert (@((J @('user', 'list')).J.data.users | Where-Object { $_.name -eq 'livetest' }).Count -eq 1) 'user not listed'
  Ok (J @('user', 'remove', 'livetest')) 'remove'
  Assert ((J @('user', 'remove', 'Administrator')).Code -eq 1) 'Administrator must not be removable'
}
Check 'script: VBS syntax check and execution through the VBScript host' {
  $st = (J @('project', 'status')).J.data
  if (-not $st.activated) { Ok (J @('runtime', 'start')) 'runtime start' }
  [IO.File]::WriteAllText((Join-Path $tmp 'ok.vbs'), "Function Add3(a, b, c)`r`n    Add3 = a + b + c`r`nEnd Function`r`n", (New-Object Text.UTF8Encoding($false)))
  [IO.File]::WriteAllText((Join-Path $tmp 'bad.vbs'), "Function Oops(`r`n x = `r`nEnd Function`r`n", (New-Object Text.UTF8Encoding($false)))
  Ok (J @('script', 'vbs-check', '--file', (Join-Path $tmp 'ok.vbs'))) 'check ok.vbs'
  $b = J @('script', 'vbs-check', '--file', (Join-Path $tmp 'bad.vbs')); Assert ($b.Code -eq 1 -and $b.J.error.message -match 'compile') 'bad code must fail the check'
  $r = J @('script', 'vbs-run', '--file', (Join-Path $tmp 'ok.vbs'), '--call', 'Add3(1, 2, 3)'); Ok $r 'run'; Assert ($r.J.data.result -eq '6') "result $($r.J.data.result)"
  $z = J @('script', 'vbs-run', '--file', (Join-Path $tmp 'ok.vbs'), '--call', '1/0'); Assert ($z.Code -eq 1 -and $z.J.error.message -match 'script error') 'run-time error not reported'
  Ok (J @('runtime', 'stop')) 'runtime stop'
}
if ($Runtime) {
  Check 'Global Script VBS in the Runtime: module + action with a 2 s cycle trigger' {
    Ok (J @('tag', 'add', 'LT_out', '--type', 'int32', '--group', 'CliLive')) 'tag'
    $st = (@((J @('project', 'startup')).J.data.start_list | Where-Object { $_.application -eq 'gscrt.exe' })[0]).on
    if (-not $st) { Ok (J @('project', 'startup', 'script', 'on', '--reopen')) 'startup on + reopen' }
    [IO.File]::WriteAllText((Join-Path $tmp 'mod.vbs'), "Option Explicit`r`n`r`nFunction LiveAdd(a, b)`r`n    LiveAdd = a + b + 100`r`nEnd Function`r`n", (New-Object Text.UTF8Encoding($false)))
    [IO.File]::WriteAllText((Join-Path $tmp 'act.vbs'), "Option Explicit`r`n`r`nFunction action`r`n    HMIRuntime.Tags(`"LT_out`").Write LiveAdd(40, 2)`r`nEnd Function`r`n", (New-Object Text.UTF8Encoding($false)))
    Ok (J @('script', 'vbs-write', 'LiveMod', '--file', (Join-Path $tmp 'mod.vbs'))) 'write module'
    Ok (J @('script', 'vbs-write', 'LiveAct', '--kind', 'action', '--file', (Join-Path $tmp 'act.vbs'))) 'write action'
    Ok (J @('runtime', 'start')) 'runtime start'
    $v = $null; foreach ($i in 1..8) { Start-Sleep 3; $v = (J @('runtime', 'tag', 'LT_out')).J.data.LT_out; if ($v -eq '142') { break } }
    Assert ($v -eq '142') "LT_out did not become 142 (action not executed): $v"
    Ok (J @('runtime', 'stop')) 'runtime stop'
    Ok (J @('script', 'vbs-delete', 'LiveAct')) 'delete action'; Ok (J @('script', 'vbs-delete', 'LiveMod')) 'delete module'
    Ok (J @('tag', 'delete', 'LT_out')) 'delete LT_out'
  }
}
Check 'picture read: the VBA helper in the Designer and the COM path give the same answer' {
  $gracs = (J @('project', 'status')).J.data.gracs
  Ok (J @('picture', 'new', 'LiveFast.Pdl', '--force')) 'picture new'
  Ok (J @('picture', 'add-object', 'LiveFast.Pdl', 'text', 'Txt_Live', '--rect', '10,10,120,24', '--set', 'Text=Live test')) 'add text'
  Ok (J @('picture', 'add-object', 'LiveFast.Pdl', 'rect', 'Rect_Live', '--rect', '10,50,80,40')) 'add rect'
  $fast = J @('picture', 'objects', 'LiveFast.Pdl', '--scripts', '--props', 'Operation')
  $env:WINCC_CLI_NO_VBA = '1'
  try { $slow = J @('picture', 'objects', 'LiveFast.Pdl', '--scripts', '--props', 'Operation') } finally { Remove-Item Env:\WINCC_CLI_NO_VBA -ErrorAction SilentlyContinue }
  Ok $fast 'objects (helper)'; Ok $slow 'objects (COM)'
  Assert ($fast.J.data.count -eq 2) "expected 2 objects, got $($fast.J.data.count)"
  Assert (($fast.J.data | ConvertTo-Json -Depth 6 -Compress) -eq ($slow.J.data | ConvertTo-Json -Depth 6 -Compress)) 'the helper and the COM path give different answers'
  Assert ((J @('project', 'vba-check')).J.data.result -eq 'ok') 'project vba-check is not ok'
  Remove-Item -LiteralPath (Join-Path $gracs 'LiveFast.Pdl') -ErrorAction SilentlyContinue
}
Check 'cleanup: delete the test tags' { foreach ($t in 'LT_bool', 'LT_i16') { Ok (J @('tag', 'delete', $t)) "delete $t" } }
Remove-Item -LiteralPath $tmp -Recurse -Force -ErrorAction SilentlyContinue
Write-Host ($(if ($script:fail -eq 0) { 'live test OK' } else { "live test: $script:fail failure(s)" }))
exit $script:fail