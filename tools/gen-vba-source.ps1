# Turns src\utils\vba\helper.vba into src\utils\VbaSource.cs (a C# string constant). build.ps1 runs it; edit the .vba file, never the .cs.
$ErrorActionPreference = 'Stop'
$root = Split-Path $PSScriptRoot -Parent
$vba = [IO.File]::ReadAllText((Join-Path $root 'src\utils\vba\helper.vba'), [Text.Encoding]::UTF8).Replace("`r`n", "`n").Replace("`n", "`r`n")
if ([string]::IsNullOrEmpty($vba)) { throw 'helper.vba is empty' }
$cs = "namespace CliAnything.WinCC.Utils`r`n{`r`n    /// <summary>GENERATED from src\utils\vba\helper.vba by tools\gen-vba-source.ps1 (build.ps1 runs it). The VBA helper that runs inside the Graphics Designer (see VbaHost).</summary>`r`n    public static class VbaSource`r`n    {`r`n        public const string Code = @`"" + $vba.Replace('"', '""') + "`";`r`n    }`r`n}`r`n"
$out = Join-Path $root 'src\utils\VbaSource.cs'
$old = if (Test-Path -LiteralPath $out) { [IO.File]::ReadAllText($out, [Text.Encoding]::UTF8) } else { '' }
if ($old -ne $cs) { [IO.File]::WriteAllText($out, $cs, (New-Object Text.UTF8Encoding($true))); Write-Host 'VbaSource.cs regenerated' }