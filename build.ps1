# Windows x64, Windows PowerShell 5.1 or PowerShell 7
$ErrorActionPreference='Stop'
$fx="$env:windir\Microsoft.NET\Framework64\v4.0.30319"
$wm="$env:windir\System32\WinMetadata"
$refs=@('System.Runtime.WindowsRuntime','System.Runtime','System.Runtime.InteropServices.WindowsRuntime','System.Threading.Tasks','System.Runtime.Extensions','System.IO','System.Runtime.InteropServices','System.Collections')|ForEach-Object {"/r:$fx\$_.dll"}
$refs+=@('Foundation','Devices','Media','Storage','System','ApplicationModel','Graphics','UI','Data')|ForEach-Object {"/r:$wm\Windows.$_.winmd"}

$files=@('BatteryPanel.cs','ConnectedDevices.cs','GalaxyBuds.cs','HeadsetPlayback.cs','App.cs','System.cs','Island.cs','Paint.cs','Extras.cs','Panels.cs','Telemetry.cs','Brightness.cs','Options.cs','History.cs','Clips.cs','Features.cs','Hardware.cs','Runtime.cs','Platform.cs','Updates.cs','Phone.cs','Remote.cs','Sessions.cs','Diagnostics.cs','Sharing.cs','ViewerHost.cs','TrustedDevices.cs','Frames.cs','WakeLease.cs','NoIp.cs','MultiAudio.cs','AudioKernel.cs','Tools.cs','Files.cs','Cast.cs') | ForEach-Object {Join-Path $PSScriptRoot "src\$_"}
$files+=Join-Path $PSScriptRoot 'src\Cooling.cs'
$files+=Join-Path $PSScriptRoot 'src\CoolingPanel.cs'
$files+=Join-Path $PSScriptRoot 'src\CaseLights.cs'
$files+=Join-Path $PSScriptRoot 'src\CoolingExtras.cs'
$files+=Join-Path $PSScriptRoot 'src\CoolingTray.cs'
$files+=Join-Path $PSScriptRoot 'src\CoolingGuard.cs'
$files+=Join-Path $PSScriptRoot 'src\QuietScene.cs'
$files+=Join-Path $PSScriptRoot 'src\QuietButton.cs'
$dash=Join-Path $PSScriptRoot 'Dashboard\Windows'
$files+=@('Bridge.cs','Host.cs','Setup.cs','Mobile.cs','Releases.cs','Recovery.cs') | ForEach-Object {Join-Path $dash $_}
$icon=Join-Path $PSScriptRoot 'src\DesktopIsland.ico'
$bin=Join-Path $PSScriptRoot 'bin'
$out=Join-Path $bin 'DesktopIsland.exe'
foreach($item in (@("$fx\csc.exe",$icon)+$files+@($refs | ForEach-Object {$_.Substring(3)}))){
    if(!(Test-Path -LiteralPath $item -PathType Leaf)){throw "Missing build dependency: $item"}
}
New-Item -ItemType Directory -Force -Path $bin | Out-Null
$curve=Join-Path $PSScriptRoot 'src\CaseCurve.local.json'
if(Test-Path -LiteralPath $curve -PathType Leaf){$refs+="/resource:$curve,case-curve"}
$cache=Join-Path $bin 'dashboard'
New-Item $cache -ItemType Directory -Force | Out-Null
$zip=Join-Path $cache 'qr-lib.zip'
if(!(Test-Path $zip)){Invoke-WebRequest -UseBasicParsing 'https://api.nuget.org/v3-flatcontainer/qrcoder/1.6.0/qrcoder.1.6.0.nupkg' -OutFile $zip}
if((Get-FileHash $zip).Hash -ne 'D84BFFE9DECF1FA2B8755610407959F998209029C3B6B95A1B282CEB9983A36F'){throw 'Invalid QRCoder archive'}
Expand-Archive -LiteralPath $zip -DestinationPath "$cache\qr-lib" -Force
$lib=Join-Path $cache 'qr-lib\lib\net40\QRCoder.dll'
$refs+=@("/r:$fx\WPF\UIAutomationClient.dll","/r:$fx\WPF\UIAutomationTypes.dll","/r:$fx\WPF\WindowsBase.dll",'/define:UNIFIED' ,'/r:System.Web.Extensions.dll','/r:System.Security.dll','/r:System.IO.Compression.dll',"/r:$lib","/resource:$lib,QRCoder.dll","/resource:$dash\index.html,index","/resource:$dash\app.js,app","/resource:$dash\manifest.json,manifest","/resource:$dash\icon.png,icon")
& "$fx\csc.exe" /r:System.Management.dll /nologo /target:winexe "/win32icon:$icon" "/out:$out" /platform:x64 /optimize+ /codepage:65001 @refs @files
if($LASTEXITCODE -ne 0){throw "Desktop Island compilation failed ($LASTEXITCODE)"}
Write-Output "Built $out"
