$ErrorActionPreference='Stop'
$root=Split-Path (Split-Path $PSScriptRoot -Parent) -Parent
$out=Join-Path $root 'bin\DesktopViewer.exe'
[IO.Directory]::CreateDirectory((Split-Path $out))|Out-Null
& "$env:windir\Microsoft.NET\Framework64\v4.0.30319\csc.exe" /nologo /target:winexe /platform:anycpu /optimize+ /codepage:65001 /r:System.Security.dll /r:System.Web.Extensions.dll "/win32icon:$root\src\DesktopIsland.ico" "/out:$out" "$PSScriptRoot\Viewer.cs" "$PSScriptRoot\Media.cs"
if($LASTEXITCODE -ne 0){throw 'Building viewer failed'}
"Built $out"
