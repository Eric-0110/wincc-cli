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
  foreach ($x in 'project','runtime','picture','tag','graphiclist','button','popup','nav','iofield','seqbutton','text','figma','image') { Assert ($g -contains $x) "group $x missing" }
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
Check 'project create rejects a bad name' { $r = J @('project', 'create', (Join-Path $env:TEMP '1bad name'), '--dry-run'); Assert ($r.Code -eq 1 -and $r.J.error.message -match 'project name') $r.J.error.message }
Check 'project create rejects a non-empty folder' { $r = J @('project', 'create', $p, '--name', 'Fresh', '--dry-run'); Assert ($r.Code -eq 1 -and $r.J.error.message -match 'not empty') $r.J.error.message }
Check 'picture new (dry run)' { $r = J @('--project', $p, 'picture', 'new', 'start', '--size', '1280x720', '--dry-run'); Assert ($r.Code -eq 0 -and $r.J.data.picture -eq 'start.Pdl' -and $r.J.data.size -eq '1280x720') "exit $($r.Code)" }
}
finally { Remove-Item -LiteralPath $p -Recurse -Force -ErrorAction SilentlyContinue }
Write-Host ($(if ($script:fail -eq 0) { 'selftest OK' } else { "selftest: $script:fail failure(s)" }))
exit $script:fail