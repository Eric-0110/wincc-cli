<#
.SYNOPSIS
  Figma frame -> native WinCC V8.1 Graphics Designer picture (.Pdl).
.EXAMPLE
  .\figma2pdl.ps1 -Url "https://www.figma.com/design/<KEY>/<Name>?node-id=12-345" -Token figd_xxx -SaveToken
  .\figma2pdl.ps1 -Url "<link without node-id>" -List
  .\figma2pdl.ps1 -Url "<link>" -Picture "Overview" -Overwrite
#>
[CmdletBinding()]
param(
  [string]$Url,
  [string]$Node,
  [string]$Token,
  [string]$Picture,
  [string]$Project,
  [string]$OutDir,
  [switch]$List,
  [switch]$DryRun,
  [switch]$Overwrite,
  [switch]$NoCapture,
  [switch]$NoGroups,
  [switch]$SmoothShapes,
  [switch]$NoShadows,
  [switch]$ReferenceImages,
  [switch]$Offline,
  [switch]$SaveToken,
  [switch]$Open,
  [string]$Framework,
  [switch]$ContentOnly,
  [string]$Pages,
  [string]$Fixture,
  [string]$FixtureRenders,
  [string]$FixtureReference,
  [string]$Job,
  [double]$Scale = 1,
  [string]$Outside,
  [string]$WorkRoot
)
$ErrorActionPreference = 'Stop'
$root = $PSScriptRoot

# WinCC automation requires a 32-bit STA host
if ([IntPtr]::Size -ne 4 -or [Threading.Thread]::CurrentThread.ApartmentState -ne 'STA') {
  $host32 = Join-Path $env:WINDIR 'SysWOW64\WindowsPowerShell\v1.0\powershell.exe'
  $argv = @('-NoProfile', '-STA', '-ExecutionPolicy', 'Bypass', '-File', $PSCommandPath)
  foreach ($k in $PSBoundParameters.Keys) {
    $v = $PSBoundParameters[$k]
    if ($v -is [System.Management.Automation.SwitchParameter]) { if ($v.IsPresent) { $argv += "-$k" } }
    else { $argv += "-$k"; $argv += [string]$v }
  }
  $ErrorActionPreference = 'Continue'   # the 32-bit child may write notes / profile lines to stderr: not an error of this relay
  & $host32 @argv
  exit $LASTEXITCODE
}

$cfgPath = Join-Path $root 'config.json'
$cfg = if (Test-Path -LiteralPath $cfgPath) { Get-Content -LiteralPath $cfgPath -Raw -Encoding UTF8 | ConvertFrom-Json } else { $null }

# Figma token: -Token > $env:FIGMA_TOKEN > %APPDATA%\wincc-cli\figma.token (DPAPI, this Windows user only; never inside the repository)
$secret = Join-Path $env:APPDATA 'wincc-cli\figma.token'
if (-not (Test-Path -LiteralPath $secret) -and (Test-Path -LiteralPath (Join-Path $root 'secrets\figma.token'))) { $secret = Join-Path $root 'secrets\figma.token' }
if (-not $Token) { $Token = $env:FIGMA_TOKEN }
if (-not $Token -and (Test-Path -LiteralPath $secret)) {
  $sec = Get-Content -LiteralPath $secret | ConvertTo-SecureString
  $Token = [Runtime.InteropServices.Marshal]::PtrToStringBSTR([Runtime.InteropServices.Marshal]::SecureStringToBSTR($sec))
}
if ($SaveToken) {
  if (-not $Token) { throw '-SaveToken needs -Token' }
  $secret = Join-Path $env:APPDATA 'wincc-cli\figma.token'
  New-Item -ItemType Directory -Force (Split-Path $secret) | Out-Null
  ConvertTo-SecureString $Token -AsPlainText -Force | ConvertFrom-SecureString | Set-Content -LiteralPath $secret
  Write-Host 'Figma token saved (DPAPI-encrypted for the current Windows user).'
}

. (Join-Path $root 'tools\ensure-project.ps1')
$projectForCheck = if ($Project) { $Project } elseif ($cfg -and $cfg.projectFile) { [string]$cfg.projectFile } else { $null }
if ((-not $DryRun -and -not $List) -or $Framework) { Ensure-WinCCProject $projectForCheck }

Add-Type -Path (Join-Path $root 'bin\Interop.GRAFEXELib.dll')
Add-Type -Path (Join-Path $root 'bin\Figma2Pdl.dll')

$o = New-Object Figma2Pdl.PipelineOptions
$o.Url = $Url; $o.NodeId = $Node; $o.Token = $Token; $o.Picture = $Picture; $o.Job = $Job
$o.WorkRoot = if ($WorkRoot) { $WorkRoot } else { Join-Path $root 'work' }
$o.Fixture = $Fixture; $o.FixtureRenders = $FixtureRenders; $o.FixtureReference = $FixtureReference
$o.Offline = $Offline.IsPresent; $o.DryRun = $DryRun.IsPresent; $o.NoCapture = $NoCapture.IsPresent; $o.ListOnly = $List.IsPresent; $o.OpenAfter = $Open.IsPresent
$o.Scale = $Scale
$o.Writer.ProjectFile = if ($Project) { $Project } elseif ($cfg -and $cfg.projectFile) { [string]$cfg.projectFile } else { $null }
$o.Writer.OutputDir = $OutDir
$o.Writer.Overwrite = $Overwrite.IsPresent
$o.Writer.EmbedImages = -not $ReferenceImages.IsPresent
$o.Mapper.Groups = -not $NoGroups.IsPresent
$o.Mapper.SmoothShapes = $SmoothShapes.IsPresent -or ($cfg -and $cfg.smoothShapes)
$o.Mapper.Shadows = -not $NoShadows.IsPresent
if ($Outside) { $o.Mapper.Outside = $Outside }
if ($cfg -and $cfg.iconMaxSize) { $o.Mapper.IconMaxSize = [int]$cfg.iconMaxSize }
if ($cfg -and $cfg.fonts) {
  $fonts = New-Object 'System.Collections.Generic.Dictionary[string,object]'
  foreach ($p in $cfg.fonts.PSObject.Properties) { $fonts[$p.Name] = [string]$p.Value }
  $o.Fonts = $fonts
}

if (($ContentOnly -or $Pages) -and -not $Framework) { throw '-ContentOnly / -Pages need -Framework <framework.json>' }
if ($Pages -and -not $ContentOnly) { throw '-Pages needs -ContentOnly (a full -Framework run always rebuilds every page and the main frame)' }
if ($ContentOnly -and -not $Pages) { throw '-ContentOnly needs -Pages a,b: name the pages to write (other content pictures carry generated buttons, I/O fields and texts)' }
if ($Framework) {
  if ($DryRun) {
    $spec = Get-Content -LiteralPath $Framework -Raw -Encoding UTF8 | ConvertFrom-Json
    $want = @(if ($Pages) { $Pages -split '[,;]' | ForEach-Object { $_.Trim() -replace '\.Pdl$', '' } | Where-Object { $_ } })
    foreach ($w in $want) { if (-not ($spec.Pages | Where-Object { $_.Picture -eq $w })) { Write-Host ("FAILED: page '" + $w + "' is not listed in " + $Framework) -ForegroundColor Red; exit 1 } }
    Write-Host ('Dry run, nothing written: ' + $(if ($ContentOnly) { 'content pictures only, ' + $spec.Main + ' unchanged' } else { $spec.Main + ' + every content picture are rebuilt (run nav apply afterwards)' }))
    $missing = 0
    foreach ($p in $spec.Pages) {
      if ($want.Count -gt 0 -and $want -notcontains $p.Picture) { continue }
      $pj = Join-Path $o.WorkRoot (Join-Path $p.Job 'plan.json'); $ok = Test-Path -LiteralPath $pj; if (-not $ok) { $missing++ }
      Write-Host ('  {0,-22} {1} / {2}   converted page: {3}' -f ($p.Picture + '.Pdl'), $p.Station, $p.Page, $(if ($ok) { 'ok' } else { 'MISSING - run figma convert for ' + $p.Job + ' first' }))
    }
    exit $(if ($missing) { 1 } else { 0 })
  }
  try {
    if ($ContentOnly) { $fr = [Figma2Pdl.Framework]::BuildContent((Resolve-Path -LiteralPath $Framework).Path, $o.WorkRoot, $o.Writer, $NoCapture.IsPresent, $Pages) }
    else { $fr = [Figma2Pdl.Framework]::Build((Resolve-Path -LiteralPath $Framework).Path, $o.WorkRoot, $o.Writer, $NoCapture.IsPresent) }
  } catch {
    $e = $_.Exception; while ($e.InnerException) { $e = $e.InnerException }
    Write-Host ('FAILED: ' + $e.Message) -ForegroundColor Red
    exit 1
  }
  Write-Host ''
  foreach ($p in $fr['pictures']) { Write-Host ('{0,-22} {1,-26} objects {2,4}  reopen {3}{4}' -f $p['picture'], $p['role'], $p['objects'], $p['reopenVerified'], $(if ($p.ContainsKey('scripts')) { '  scripts ' + $p['scripts'] + '  picture windows ' + $p['pictureWindows'] } else { '' })) }
  if ($fr.ContainsKey('navigation')) { Write-Host 'Navigation:'; $fr['navigation'] | ForEach-Object { Write-Host ('  ' + $_) } }
  if ($fr.ContainsKey('checks')) { foreach ($k in $fr['checks']) { if ($k.ContainsKey('fullFrameSimilarity')) { Write-Host ('Composite {0}: frame {1} %, content area {2} %' -f $k['page'], $k['fullFrameSimilarity'], $k['contentAreaSimilarity']) } elseif ($k.ContainsKey('contentAreaSimilarity')) { Write-Host ('Content {0}: {1} % of the content area matches the Figma page render  ({2})' -f $k['page'], $k['contentAreaSimilarity'], $k['compare']) } else { Write-Host ('Content {0}: {1}' -f $k['page'], $k['note']) } } }
  $w = $fr['warnings']; if ($w -and $w.Count) { Write-Host ('Warnings: ' + $w.Count); $w | ForEach-Object { Write-Host ('  - ' + $_) } }
  exit 0
}

try {
  $r = [Figma2Pdl.Pipeline]::Run($o)
} catch {
  $e = $_.Exception; while ($e.InnerException) { $e = $e.InnerException }
  Write-Host ('FAILED: ' + $e.Message) -ForegroundColor Red
  if ($env:WINCC_CLI_TRACE) { Write-Host $e.ToString() }
  exit 1
}

if ($r.ContainsKey('frames')) {
  Write-Host ('File: ' + $r['file'])
  $r['frames'] | ForEach-Object { [pscustomobject]$_ } | Format-Table page, id, name, type, size -AutoSize | Out-String -Width 220 | Write-Host
  Write-Host 'Pick a frame with -Node <id> (or use a link that contains node-id).'
  exit 0
}
Write-Host ''
Write-Host ('Picture : ' + $r['picture'] + '  (' + $r['size'] + ')')
if ($r.ContainsKey('pdl')) { Write-Host ('PDL     : ' + $r['pdl']); Write-Host ('Objects : ' + $r['objects'] + ' (texts ' + $r['texts'] + ', shapes ' + $r['shapes'] + ', images ' + $r['images'] + ', svg ' + $r['svgs'] + ', groups ' + $r['groups'] + ')  reopen verified: ' + $r['reopenVerified']) }
if ($r.ContainsKey('similarity')) { Write-Host ('Visual  : ' + $r['similarity'] + ' % pixels match the Figma render (mean diff ' + $r['meanAbsDiff'] + ')') }
if ($r.ContainsKey('compare')) { Write-Host ('Compare : ' + $r['compare']) }
Write-Host ('Report  : ' + (Join-Path $r['job'] 'report.md'))
if ($env:WINCC_CLI_PROFILE) { [Figma2Pdl.Profile]::Report() }
$w = $r['warnings']; if ($w -and $w.Count) { Write-Host ('Warnings: ' + $w.Count); $w | Select-Object -First 15 | ForEach-Object { Write-Host ('  - ' + $_) } }