$ErrorActionPreference='Stop'
& (Join-Path $PSScriptRoot 'build.ps1')
$fx="$env:windir\Microsoft.NET\Framework64\v4.0.30319"
$bin=Join-Path $PSScriptRoot 'bin'
$icon=Join-Path $PSScriptRoot 'src\DesktopIsland.ico'
$source=Join-Path $PSScriptRoot 'installer\Setup.cs'
& "$fx\csc.exe" /nologo /target:winexe "/win32icon:$icon" "/out:$bin\DesktopIsland-Setup.exe" /platform:x64 /optimize+ /codepage:65001 "/resource:$bin\DesktopIsland.exe,Payload" /r:Microsoft.CSharp.dll $source
if($LASTEXITCODE -ne 0){throw 'Installer build failed'}
[IO.File]::WriteAllText("$bin\portable.flag","6.0.5")
Compress-Archive -LiteralPath "$bin\DesktopIsland.exe","$bin\portable.flag" -DestinationPath "$bin\DesktopIsland-Portable.zip" -Force
Write-Output "Installer and portable archive built in $bin"
