# Graphics Designer automation only works while WinCC Explorer has the project open.
function Ensure-WinCCProject([string]$mcp) {
  $name = if ($mcp) { [IO.Path]::GetFileName($mcp) } else { $null }
  $exp = Get-Process WinCCExplorer -ErrorAction SilentlyContinue | Select-Object -First 1
  if ($exp) {
    $title = $exp.MainWindowTitle
    if ($name -and $title -and $title -notlike "*$name*") { throw "WinCC Explorer shows '$title', not $mcp. Open the target project (or pass -Project) and retry." }
    return
  }
  if (-not $mcp) { throw 'WinCC Explorer is not running and no project is configured (config.json projectFile or -Project).' }
  if (-not (Test-Path -LiteralPath $mcp)) { throw "Project file not found: $mcp" }
  $inst = (Get-ItemProperty 'HKLM:\SOFTWARE\WOW6432Node\Siemens\WinCC\Setup' -ErrorAction SilentlyContinue).Inst_Path
  if (-not $inst) { $inst = 'C:\Program Files (x86)\Siemens\WinCC' }
  Write-Host "Opening WinCC project $mcp in WinCC Explorer ..."
  Start-Process -FilePath (Join-Path $inst 'bin\WinCCExplorer.exe') -ArgumentList ('"' + $mcp + '"')
  $deadline = (Get-Date).AddSeconds(240)
  while ((Get-Date) -lt $deadline) {
    Start-Sleep -Seconds 3
    $exp = Get-Process WinCCExplorer -ErrorAction SilentlyContinue | Select-Object -First 1
    if ($exp -and $exp.MainWindowTitle -like "*$name*") { Start-Sleep -Seconds 5; return }
  }
  throw 'WinCC Explorer did not open the project in time.'
}