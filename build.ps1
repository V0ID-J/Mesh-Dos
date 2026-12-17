# Builds MESHDOS.EXE with the C# compiler that ships with Windows. Nothing is downloaded or installed.
#   .\build.ps1                          whole app -> out\app\ (MESHDOS.EXE, the WebView2 DLLs, web\, README.TXT)
#   .\build.ps1 -NoWeb                   only compile, leave out\app\web alone
#   .\build.ps1 -Only Core.cs,Proto.cs -Out check.dll   compile a few files as a library into out\ (module check)
param([string[]]$Only, [string]$Out = 'MESHDOS.EXE', [switch]$Exe, [switch]$NoWeb, [string]$Dir = 'out\app')
$ErrorActionPreference = 'Stop'
$root = $PSScriptRoot
$src = Join-Path $root 'src'
$app = Join-Path $root $Dir
$fw = 'C:\Windows\Microsoft.NET\Framework64\v4.0.30319'
$wm = 'C:\Windows\System32\WinMetadata'
$a = @('/nologo', '/platform:x64', '/optimize+', '/codepage:65001', '/warn:3', '/nowarn:1685,0067')
$a += 'System.dll','System.Core.dll','System.Security.dll','System.Drawing.dll','System.Windows.Forms.dll','System.Runtime.dll','System.Runtime.WindowsRuntime.dll','System.Runtime.InteropServices.WindowsRuntime.dll','System.Threading.Tasks.dll' | ForEach-Object { "/r:$_" }
$a += 'Windows.Foundation.winmd','Windows.Devices.winmd','Windows.Storage.winmd' | ForEach-Object { "/r:$wm\$_" }
$a += "/r:$(Join-Path $root 'lib\Microsoft.Web.WebView2.Core.dll')"
if ($Only) {
    $dst = Join-Path $root 'out'
    New-Item -ItemType Directory -Force $dst | Out-Null
    $files = $Only | ForEach-Object { $_ -split ',' } | ForEach-Object {
        if ([IO.Path]::IsPathRooted($_)) { $_ } else { (Get-ChildItem $src -Recurse -Filter $_ | Select-Object -First 1).FullName }
    }
    $a += if ($Exe) { '/target:exe' } else { '/target:library' }
} else {
    $dst = $app
    New-Item -ItemType Directory -Force $dst | Out-Null
    $files = Get-ChildItem $src -Recurse -Filter *.cs | ForEach-Object FullName
    $a += '/target:winexe', "/win32manifest:$(Join-Path $root 'res\app.manifest')", "/win32icon:$(Join-Path $root 'res\meshdos.ico')"
    # /win32icon and /win32manifest can be combined; they cannot be combined with /win32res
}
$a += "/out:$(Join-Path $dst $Out)"
& "$fw\csc.exe" $a $files
if ($LASTEXITCODE -ne 0) { Write-Output "BUILD FAILED ($LASTEXITCODE)"; exit 1 }
if (-not $Only) {
    foreach ($f in 'Microsoft.Web.WebView2.Core.dll', 'Microsoft.Web.WebView2.WinForms.dll', 'WebView2Loader.dll', 'WebView2-LICENSE.txt') {
        Copy-Item (Join-Path $root "lib\$f") $dst -Force
    }
    if (-not $NoWeb) {
        $web = Join-Path $dst 'web'
        if (Test-Path $web) { Remove-Item $web -Recurse -Force }
        if (Test-Path (Join-Path $root 'web')) { Copy-Item (Join-Path $root 'web') $web -Recurse -Force } else { New-Item -ItemType Directory $web | Out-Null }
    }
    $readme = @'
MESHDOS
=======

A chat, contacts, map and radio program for a MeshCore radio, for Windows 11.

Start it: double-click MESHDOS.EXE. Keep every file and folder in this folder together
(MESHDOS.EXE, the three .dll files and the folder called web).

First start: choose "Connect my radio" (Bluetooth; Windows asks for the radio's PIN
once when it pairs) or "Try the demo" to look around with an invented radio.

Needs the Microsoft Edge WebView2 Runtime. It is part of Windows 11. If MESHDOS says
it is missing, install the "Evergreen Standalone Installer" from microsoft.com
(search for: WebView2 Runtime).

Your files
  data\meshdos.ini   settings (same format as the DOS version)
  data\history\      your chats, one folder per radio (same format as the DOS version)
  data\ui.json       look and feel choices
  data\reach.json    which radios were heard linking to each other (ids, times and signal, no messages)
  data\window.json   size and place of the window
  data\webview\      the cache of the built-in web view
Copy the data folder to keep your chats when you move the program. If this folder cannot
be written to (for example in Program Files), the data folder is made under
%LOCALAPPDATA%\MESHDOS instead.

Privacy
  Nothing you write, no name, no key and no position is sent anywhere. The map loads
  pictures from tiles.openfreemap.org (they see which area you look at). If you switch on
  MeshMapper coverage, meshmapper.net sees which area you look at, too.

For testers
  MESHDOS.EXE /SELFTEST result.txt          runs the built-in tests without a window
  MESHDOS.EXE /UITEST script.js outfolder   runs the app off screen and drives it with a script
                                            (pictures and a log go to outfolder)
'@
    Set-Content -Path (Join-Path $dst 'README.TXT') -Value $readme -Encoding UTF8
}
Write-Output "BUILD OK -> $(Join-Path $dst $Out)"
