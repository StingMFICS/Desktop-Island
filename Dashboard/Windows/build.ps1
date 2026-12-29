param([switch]$QA)
$ErrorActionPreference='Stop'
$root=Split-Path (Split-Path $PSScriptRoot)
$src=Join-Path $root 'src'
$fx="$env:windir\Microsoft.NET\Framework64\v4.0.30319"
$wm="$env:windir\System32\WinMetadata"
$out=Join-Path $root 'bin\dashboard'
New-Item $out -ItemType Directory -Force | Out-Null
$zip=Join-Path $out 'qr-lib.zip'
if(!(Test-Path $zip)){Invoke-WebRequest -UseBasicParsing 'https://api.nuget.org/v3-flatcontainer/qrcoder/1.6.0/qrcoder.1.6.0.nupkg' -OutFile $zip}
if((Get-FileHash $zip).Hash -ne 'D84BFFE9DECF1FA2B8755610407959F998209029C3B6B95A1B282CEB9983A36F'){throw 'Invalid QRCoder archive'}
Expand-Archive -LiteralPath $zip -DestinationPath "$out\qr-lib" -Force
$lib=Join-Path $out 'qr-lib\lib\net40\QRCoder.dll'
$target=Join-Path $out 'PCDashboard.exe'
$flags=@()
if($QA){$flags+='/define:QA';$target=Join-Path $out 'DashboardQA.exe'}
Push-Location $PSScriptRoot
try {
$refs=@('System.Runtime.WindowsRuntime','System.Runtime','System.Runtime.InteropServices.WindowsRuntime','System.Threading.Tasks','System.Runtime.Extensions','System.IO','System.Runtime.InteropServices','System.Collections')|ForEach-Object {"/r:$fx\$_.dll"}
$refs+=@('Foundation','Devices','Media','Storage','System','ApplicationModel','Graphics','UI','Data')|ForEach-Object {"/r:$wm\Windows.$_.winmd"}
$files=@('System.cs','MultiAudio.cs','AudioKernel.cs','Hardware.cs','Brightness.cs')|ForEach-Object {Join-Path $src $_}
& "$fx\csc.exe" /nologo /target:winexe "/win32icon:$src\DesktopIsland.ico" "/out:$target" @flags /platform:x64 /optimize+ /codepage:65001 /r:System.Management.dll /r:System.Web.Extensions.dll /r:System.Security.dll /r:System.IO.Compression.dll /resource:index.html,index /resource:icon.png,icon "/r:$lib" "/resource:$lib,QRCoder.dll" /resource:app.js,app /resource:manifest.json,manifest @refs @files Telemetry.cs Host.cs Bridge.cs Setup.cs Mobile.cs Releases.cs Recovery.cs
if($LASTEXITCODE -ne 0){throw 'Build failed'}
Get-Item $target | Select-Object Name,Length

} finally {Pop-Location}
