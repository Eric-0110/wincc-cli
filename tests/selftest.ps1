# Offline self test: needs only the built exe (no WinCC project, no Runtime). Run after every build.
#   powershell -NoProfile -ExecutionPolicy Bypass -File tests\selftest.ps1
$ErrorActionPreference = 'Stop'
$root = Split-Path $PSScriptRoot -Parent
$cli = Join-Path $root 'bin\cli-anything-wincc.exe'
if (-not (Test-Path -LiteralPath $cli)) { throw "not built: run build.ps1" }
$script:fail = 0
function J([string[]]$a) { $o = & $cli --json @a; [pscustomobject]@{ Code = $LASTEXITCODE; J = (@($o)[-1] | ConvertFrom-Json) } }
function Check([string]$what, [scriptblock]$t) { try { & $t; Write-Host "PASS $what" } catch { $script:fail++; Write-Host "FAIL $what :: $($_.Exception.Message)" } }
function Assert($c, [string]$m) { if (-not $c) { throw $m } }

Check 'version' { $r = J @('--version'); Assert ($r.Code -eq 0) "exit $($r.Code)" }
Check 'every group registered' {
  $r = J @('commands'); $g = @($r.J.data.commands | ForEach-Object { $_.command.Split(' ')[0] } | Select-Object -Unique)
  foreach ($x in 'project','runtime','picture','tag','graphiclist','button','popup','nav','iofield','seqbutton','text','figma','image','alarm','archive','user','script') { Assert ($g -contains $x) "group $x missing" }
}
Check 'unknown group fails' { $r = J @('nosuch', 'x'); Assert ($r.Code -eq 1 -and $r.J.error.type -eq 'CliException') "exit $($r.Code)" }
Check 'unknown option fails' { $r = J @('picture', 'list', '--bogus'); Assert ($r.Code -eq 1) "exit $($r.Code)" }
Check 'bad --project fails clearly' { $r = J @('--project', (Join-Path $env:TEMP 'no-such-wincc-project'), 'project', 'status'); Assert ($r.Code -eq 1 -and $r.J.error.message -match 'no WinCC project') $r.J.error.message }

# a fake project: .mcp + .wincc\configs with the example configs -> offline click tests of button / popup / nav
$p = Join-Path $env:TEMP ('wincc-selftest-' + [guid]::NewGuid().ToString('N').Substring(0, 8))
try {
  New-Item -ItemType Directory -Force (Join-Path $p '.wincc\configs'), (Join-Path $p 'GraCS') | Out-Null
  Set-Content -LiteralPath (Join-Path $p 'Test.mcp') -Value '' -Encoding ASCII
  Set-Content -LiteralPath (Join-Path $p '.wincc\project.json') -Value '{ "dsn": "CC_Test", "screen": [1920, 1080] }' -Encoding ASCII
  Copy-Item (Join-Path $root 'templates\examples\demo\*.json') (Join-Path $p '.wincc\configs')
  Check 'project found from --project' { $r = J @('--project', $p, 'project', 'status'); Assert ($r.J.data.found_by -eq '--project') $r.J.data.found_by; Assert ($r.J.data.dsn -eq 'CC_Test') $r.J.data.dsn }
  Check 'button test (offline)' { $r = J @('--project', $p, 'button', 'test'); Assert ($r.Code -eq 0 -and $r.J.data.failures -eq 0) "exit $($r.Code)" }
  Check 'popup test (offline)'  { $r = J @('--project', $p, 'popup', 'test');  Assert ($r.Code -eq 0 -and $r.J.data.failures -eq 0) "exit $($r.Code)" }
  Check 'nav test (offline)'    { $r = J @('--project', $p, 'nav', 'test');    Assert ($r.Code -eq 0 -and $r.J.data.failures -eq 0) "exit $($r.Code)" }
  # native buttons without slices: pairs in every resting start state (0 both available, 2 first done, 4 second done) + a select group
  $nat = '{ "on": { "back": "#00C2B8", "text": "#04131F" }, "off": { "back": "#163049", "text": "#E6EEF5" }, "disabled": { "back": "#111F30", "text": "#4C6A82" } }'
  $cfg = '{ "picture": "N.Pdl", "tagGroup": "T_Btn", "listPrefix": "T_", "gracsSubdir": "T", ' +
         '"text": { "normal": "#E6EEF5", "active": "#04131F", "disabled": "#4C6A82" }, "sub": { "normal": "#9FB3C8", "active": "#04131F", "disabled": "#4C6A82" }, "groups": [ ' +
         '{ "id": "P0", "tag": "T_P0", "kind": "pair", "native": ' + $nat + ', "buttons": [ { "key": "A1", "rect": [0, 0, 70, 30] }, { "key": "A2", "rect": [80, 0, 70, 30] } ] }, ' +
         '{ "id": "P2", "tag": "T_P2", "kind": "pair", "initial": 2, "native": ' + $nat + ', "buttons": [ { "key": "B1", "rect": [0, 40, 70, 30] }, { "key": "B2", "rect": [80, 40, 70, 30] } ] }, ' +
         '{ "id": "P4", "tag": "T_P4", "kind": "pair", "initial": 4, "native": ' + $nat + ', "buttons": [ { "key": "C1", "rect": [0, 80, 70, 30] }, { "key": "C2", "rect": [80, 80, 70, 30] } ] }, ' +
         '{ "id": "S", "tag": "T_S", "kind": "select", "initial": 1, "native": { "on": { "back": "#00C2B8", "text": "#04131F" }, "off": { "back": "#163049", "text": "#E6EEF5" } }, "buttons": [ { "key": "D1", "rect": [0, 120, 70, 30] }, { "key": "D2", "rect": [80, 120, 70, 30] } ] } ] }'
  [IO.File]::WriteAllText((Join-Path $p '.wincc\configs\button-native.json'), $cfg, (New-Object Text.UTF8Encoding($false)))
  Check 'button test: native pairs (start 0 / 2 / 4) and select, offline' {
    $r = J @('--project', $p, 'button', 'test', '--config', 'configs\button-native.json'); Assert ($r.Code -eq 0 -and $r.J.data.failures -eq 0) "exit $($r.Code) failures $($r.J.data.failures)"
  }
  Check '--config: relative to .wincc\ or to configs\' {
    $r = J @('--project', $p, 'button', 'test', '--config', 'button-native.json'); Assert ($r.Code -eq 0) "configs-relative: exit $($r.Code) $($r.J.error.message)"
    Copy-Item (Join-Path $root 'templates\configs\alarm.json') (Join-Path $p '.wincc\configs\alarm-x.json')
    foreach ($c in 'configs\alarm-x.json', 'alarm-x.json') { $r = J @('--project', $p, 'alarm', 'plan', '--config', $c); Assert ($r.J.error.message -notmatch 'config not found') "alarm --config $c : $($r.J.error.message)" }
  }
Check 'project create rejects a bad name' { $r = J @('project', 'create', (Join-Path $env:TEMP '1bad name'), '--dry-run'); Assert ($r.Code -eq 1 -and $r.J.error.message -match 'project name') $r.J.error.message }
Check 'project create rejects a non-empty folder' { $r = J @('project', 'create', $p, '--name', 'Fresh', '--dry-run'); Assert ($r.Code -eq 1 -and $r.J.error.message -match 'not empty') $r.J.error.message }
Check 'picture new (dry run)' { $r = J @('--project', $p, 'picture', 'new', 'start', '--size', '1280x720', '--dry-run'); Assert ($r.Code -eq 0 -and $r.J.data.picture -eq 'start.Pdl' -and $r.J.data.size -eq '1280x720') "exit $($r.Code)" }
  # ---- project setup (INI files), scripts (files), argument checks that need no WinCC
  $gr = Join-Path $p ($env:COMPUTERNAME + '\GraCS'); New-Item -ItemType Directory -Force $gr | Out-Null
  Set-Content -LiteralPath (Join-Path $gr 'GraCS.ini') -Value "[Performance]`r`nTextCompatibilityMode=1`r`n[MainWindow]`r`nCaption=1`r`nFullScreen=0`r`n" -Encoding ASCII
  Set-Content -LiteralPath (Join-Path $p 'GraCS\Home.Pdl') -Value 'x' -Encoding ASCII
  Check 'project start-picture sets and reads BasePicture' {
    $r = J @('--project', $p, 'project', 'start-picture', 'home'); Assert ($r.Code -eq 0 -and $r.J.data.start_picture -eq 'Home.Pdl') "set: exit $($r.Code) $($r.J.data.start_picture)"
    $r = J @('--project', $p, 'project', 'start-picture'); Assert ($r.J.data.start_picture -eq 'Home.Pdl') "read back: $($r.J.data.start_picture)"
    $r = J @('--project', $p, 'project', 'start-picture', 'nosuch'); Assert ($r.Code -eq 1 -and $r.J.error.message -match 'not found') $r.J.error.message
  }
  Check 'project window --set' {
    $r = J @('--project', $p, 'project', 'window', '--set', 'FullScreen=1,Caption=0'); Assert ($r.Code -eq 0 -and $r.J.data.window.FullScreen -eq '1' -and $r.J.data.window.Caption -eq '0') "exit $($r.Code)"
    $r = J @('--project', $p, 'project', 'window', '--set', 'Bogus=1'); Assert ($r.Code -eq 1 -and $r.J.error.message -match 'unknown window option') $r.J.error.message
  }
  $code = "Option Explicit`r`n`r`nFunction Twice(x)`r`n    Twice = x * 2`r`nEnd Function`r`n`r`nSub Hello()`r`nEnd Sub`r`n"
  Check 'script vbs-write module round trip (files only)' {
    $r = J @('--project', $p, 'script', 'vbs-write', 'Util', '--code', $code, '--no-check'); Assert ($r.Code -eq 0) "write: exit $($r.Code) $($r.J.error.message)"
    Assert (Test-Path (Join-Path $p 'ScriptLib\Util.bmo')) 'no .bmo'; Assert (Test-Path (Join-Path $p 'ScriptLib\Util.json')) 'no .json'
    $r = J @('--project', $p, 'script', 'vbs-read', 'Util'); Assert ($r.J.data.code -eq $code) 'code differs after read back'
    $r = J @('--project', $p, 'script', 'list'); $m = @($r.J.data.vbs_modules)[0]; Assert ($m.name -eq 'Util' -and $m.procedures -match 'Twice\(x\)' -and $m.procedures -match 'Hello') "list: $($m.procedures)"
  }
  Check 'script vbs-write action: trigger, used list' {
    $a = "Option Explicit`r`nFunction action`r`n    Dim v: v = Twice(2)`r`nEnd Function`r`n"
    $r = J @('--project', $p, 'script', 'vbs-write', 'Tick', '--kind', 'action', '--code', $a, '--no-check'); Assert ($r.Code -eq 0) "exit $($r.Code) $($r.J.error.message)"
    $r = J @('--project', $p, 'script', 'list'); $x = @($r.J.data.vbs_actions)[0]; Assert ($x.name -eq 'Tick' -and $x.triggers -eq 1) "triggers $($x.triggers)"
    $cvb = [Text.Encoding]::Unicode.GetString([IO.File]::ReadAllBytes((Join-Path $p 'Config\UsedVBSModules.cvb')))
    Assert ($cvb -match 'scriptlib\\Util\.bmo' -and $cvb -match 'scriptact\\Tick\.bac') "used list: $cvb"
    $r = J @('--project', $p, 'script', 'vbs-write', 'Bad', '--kind', 'action', '--code', "Function Other()`r`nEnd Function", '--no-check'); Assert ($r.Code -eq 1 -and $r.J.error.message -match 'Function action') $r.J.error.message
  }
  Check 'script vbs-delete backs up and updates the used list' {
    $r = J @('--project', $p, 'script', 'vbs-delete', 'Tick'); Assert ($r.Code -eq 0 -and (Test-Path $r.J.data.backup)) "exit $($r.Code)"
    $r = J @('--project', $p, 'script', 'vbs-delete', 'Util'); Assert ($r.Code -eq 0) "exit $($r.Code)"
    Assert (-not (Test-Path (Join-Path $p 'ScriptLib\Util.json'))) 'json left behind'
    $r = J @('--project', $p, 'script', 'vbs-read', 'Util'); Assert ($r.Code -eq 1) 'deleted module still readable'
  }
  Check 'script vbs-write rejects a module without Function / Sub' { $r = J @('--project', $p, 'script', 'vbs-write', 'Empty', '--code', 'x = 1', '--no-check'); Assert ($r.Code -eq 1 -and $r.J.error.message -match 'Function / Sub') $r.J.error.message }
  Check 'tag add checks the name and type before touching WinCC' {
    $r = J @('--project', $p, 'tag', 'add', 'Bad.Name'); Assert ($r.Code -eq 1 -and $r.J.error.message -match 'tag name') $r.J.error.message
    $r = J @('--project', $p, 'tag', 'add', 'T1', '--type', 'nosuch'); Assert ($r.Code -eq 1 -and $r.J.error.message -match 'unknown tag type') $r.J.error.message
    $r = J @('--project', $p, 'tag', 'add', 'T1', '--min', 'abc'); Assert ($r.Code -eq 1 -and $r.J.error.message -match 'must be a number') $r.J.error.message
  }
  Check 'alarm / archive / user / language argument checks' {
    $r = J @('--project', $p, 'alarm', 'add', 'abc'); Assert ($r.Code -eq 1 -and $r.J.error.message -match 'must be a number') $r.J.error.message
    $r = J @('--project', $p, 'archive', 'trigger-add', 'T', '--base', 'nosuch'); Assert ($r.Code -eq 1 -and $r.J.error.message -match '--base') $r.J.error.message
    $r = J @('--project', $p, 'user', 'add', 'this-user-name-is-far-too-long-to-fit'); Assert ($r.Code -eq 1 -and $r.J.error.message -match 'user name') $r.J.error.message
    $r = J @('--project', $p, 'project', 'language-add', 'abc'); Assert ($r.Code -eq 1 -and $r.J.error.message -match 'language id') $r.J.error.message
    $r = J @('--project', $p, 'project', 'startup', 'script', 'maybe'); Assert ($r.Code -eq 1 -and $r.J.error.message -match 'on or off') $r.J.error.message
  }
    Check 'picture add-object / set-props / set-script / clone / new --back: argument checks before WinCC is touched' {
    $r = J @('--project', $p, 'picture', 'add-object', 'x.Pdl', 'text', 'bad name'); Assert ($r.Code -eq 1 -and $r.J.error.message -match 'object name') $r.J.error.message
    $r = J @('--project', $p, 'picture', 'add-object', 'x.Pdl', 'gizmo', 'o1'); Assert ($r.Code -eq 1 -and $r.J.error.message -match 'unknown type') $r.J.error.message
    $r = J @('--project', $p, 'picture', 'add-object', 'x.Pdl', 'text', 'o1', '--rect', '1,2,3'); Assert ($r.Code -eq 1 -and $r.J.error.message -match '--rect') $r.J.error.message
    $r = J @('--project', $p, 'picture', 'add-object', 'x.Pdl', 'text', 'o1', '--set', 'NoEquals'); Assert ($r.Code -eq 1 -and $r.J.error.message -match 'Property=value') $r.J.error.message
    $r = J @('--project', $p, 'picture', 'add-object', 'x.Pdl', 'text', 'o1', '--trend', 'a=b'); Assert ($r.Code -eq 1 -and $r.J.error.message -match 'trend / alarm') $r.J.error.message
    $r = J @('--project', $p, 'picture', 'add-object', 'x.Pdl', 'Not.Registered.Control', 'o1'); Assert ($r.Code -eq 1 -and $r.J.error.message -match 'not registered') $r.J.error.message
    $r = J @('--project', $p, 'picture', 'set-props', 'x.Pdl', '--set', 'A=1'); Assert ($r.Code -eq 1 -and $r.J.error.message -match '--match') $r.J.error.message
    $r = J @('--project', $p, 'picture', 'set-props', 'x.Pdl', '--match', 'a*'); Assert ($r.Code -eq 1 -and $r.J.error.message -match '--set') $r.J.error.message
    $r = J @('--project', $p, 'picture', 'set-script', 'x.Pdl', 'o1', 'OnClick'); Assert ($r.Code -eq 1 -and $r.J.error.message -match '--file') $r.J.error.message
    $r = J @('--project', $p, 'picture', 'set-script', 'x.Pdl', 'o1', 'OnClick', '--code', 'x=1', '--replace', '--add'); Assert ($r.Code -eq 1 -and $r.J.error.message -match 'exclude') $r.J.error.message
    $r = J @('--project', $p, 'picture', 'clone', 'a.Pdl', 'a.Pdl'); Assert ($r.Code -eq 1 -and ($r.J.error.message -match 'same|not found')) $r.J.error.message
    $r = J @('--project', $p, 'picture', 'clone', 'a.Pdl', 'b.Pdl', '--rename', 'noequals'); Assert ($r.Code -eq 1 -and $r.J.error.message -match 'old=new') $r.J.error.message
    $r = J @('--project', $p, 'picture', 'new', 'n1', '--back', 'red', '--dry-run'); Assert ($r.Code -eq 1 -and $r.J.error.message -match '#0A0F1C') $r.J.error.message
    $r = J @('--project', $p, 'picture', 'new', 'n1', '--back', '#0A0F1C', '--dry-run'); Assert ($r.Code -eq 0 -and $r.J.data.back -eq '#0A0F1C') "exit $($r.Code)"
    $h = & $cli project restart-designer --help; Assert (($h -join ' ') -match '--force') 'restart-designer has no --force'
  }
Check 'runtime click / probe --click / --type are refused without --ui' {
    $r = J @('--project', $p, 'runtime', 'click', '10', '10'); Assert ($r.Code -eq 1 -and $r.J.error.message -match 'refused by default') $r.J.error.message
    $r = J @('--project', $p, 'runtime', 'probe', '--click', '10,10'); Assert ($r.Code -eq 1 -and $r.J.error.message -match 'refused by default') $r.J.error.message
    $r = J @('--project', $p, 'runtime', 'probe', '--type', 'x'); Assert ($r.Code -eq 1 -and $r.J.error.message -match 'refused by default') $r.J.error.message
  }}
finally { Remove-Item -LiteralPath $p -Recurse -Force -ErrorAction SilentlyContinue }
Write-Host ($(if ($script:fail -eq 0) { 'selftest OK' } else { "selftest: $script:fail failure(s)" }))
exit $script:fail