# Runs the tour against out\app\MESHDOS.EXE. No window appears.   .\tests\tour.ps1 [-Out folder] [-Script file]
param([string]$Out = 'out\tour', [string]$Script = 'tests\tour.js')
$root = Split-Path -Parent $PSScriptRoot
$full = [IO.Path]::GetFullPath([IO.Path]::Combine($root, $Out))
$js = [IO.Path]::GetFullPath([IO.Path]::Combine($root, $Script))
# an old result is replaced, but only a folder that this test made
if ((Test-Path (Join-Path $full 'uitest.log')) -and $full.StartsWith((Join-Path $root 'out\'))) {
    # the browser part of the last run needs a few seconds to let go of its files
    for ($i = 0; $i -lt 20 -and (Test-Path $full); $i++) { try { Remove-Item $full -Recurse -Force -ErrorAction Stop } catch { Start-Sleep -Milliseconds 500 } }
    if (Test-Path $full) { "The old result in $full is still in use."; exit 1 }
}
$p = Start-Process (Join-Path $root 'out\app\MESHDOS.EXE') -ArgumentList '/UITEST', "`"$js`"", "`"$full`"" -PassThru
$null = $p.Handle
$p.WaitForExit()
Get-Content (Join-Path $full 'uitest.log') -Encoding UTF8 | Where-Object { $_ -match 'FAULT|ERROR|EXCEPTION|problem|done after|RESULT|TOUR|LIMIT|console|browser|host:|^  ' }
"exit code $($p.ExitCode), $(@(Get-ChildItem $full -Filter *.png).Count) pictures in $full"
exit $p.ExitCode
