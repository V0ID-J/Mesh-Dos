# Runs a small script off screen against the page files in web\ (no build needed for page changes). No window appears.
#   .\tests\try.ps1 -Name reach -Script tests\try-reach.js [-App out\app]
# Every name has its own result folder out\try-<name>, so several can run at the same time.
param([Parameter(Mandatory)][string]$Name, [Parameter(Mandatory)][string]$Script, [string]$App = 'out\app')
$root = Split-Path -Parent $PSScriptRoot
$out = Join-Path $root "out\try-$Name"
$js = [IO.Path]::GetFullPath([IO.Path]::Combine($root, $Script))
for ($i = 0; $i -lt 20 -and (Test-Path $out); $i++) { try { Remove-Item $out -Recurse -Force -ErrorAction Stop } catch { Start-Sleep -Milliseconds 500 } }
if (Test-Path $out) { "The old result in $out is still in use."; exit 1 }
$p = Start-Process (Join-Path $root "$App\MESHDOS.EXE") -ArgumentList '/UITEST', "`"$js`"", "`"$out`"", '/WEB', "`"$(Join-Path $root 'web')`"" -PassThru
$null = $p.Handle
$p.WaitForExit()
Get-Content (Join-Path $out 'uitest.log') -Encoding UTF8 | Select-Object -Last 60
"exit code $($p.ExitCode), $(@(Get-ChildItem $out -Filter *.png).Count) pictures in $out"
exit $p.ExitCode