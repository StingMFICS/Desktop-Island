param(
  [string]$Tools="$env:ANDROID_SDK_ROOT\build-tools\35.0.0",
  [string]$Platform="$env:ANDROID_SDK_ROOT\platforms\android-35\android.jar",
  [Parameter(Mandatory=$true)][string]$KeyStore
)
$ErrorActionPreference='Stop'
function Invoke-BuildTool($ToolPath,[string[]]$Arguments){
  & $ToolPath @Arguments
  if($LASTEXITCODE -ne 0){throw "Build tool failed: $ToolPath ($LASTEXITCODE)"}
}
if(!$env:DASHBOARD_SIGN_PASS){throw 'Set DASHBOARD_SIGN_PASS first'}
$Tools=(Resolve-Path $Tools).Path
$Platform=(Resolve-Path $Platform).Path
$KeyStore=(Resolve-Path $KeyStore).Path
$bin="$env:JAVA_HOME\bin"
$target=Join-Path (Split-Path (Split-Path $PSScriptRoot)) 'bin\dashboard'
$build=Join-Path $target ([Guid]::NewGuid().ToString())
foreach($dir in 'gen','classes','dex','assets'){New-Item "$build\$dir" -ItemType Directory -Force | Out-Null}
Push-Location $build
try {
  [xml]$xml=Get-Content "$PSScriptRoot\AndroidManifest.xml" -Raw
  $ns='http://schemas.android.com/apk/res/android'
  $tag=$xml.manifest.GetAttribute('versionCode',$ns)+'|'+$xml.manifest.GetAttribute('versionName',$ns)
  if($tag -notmatch '^[1-9][0-9]{0,8}\|[0-9]{1,6}(\.[0-9]{1,6}){1,3}$'){throw 'Invalid update metadata'}
  [IO.File]::WriteAllText("$build\assets\dashboard-version.txt",$tag,[Text.Encoding]::ASCII)
  Invoke-BuildTool "$Tools\aapt2.exe" @('compile','--dir',"$PSScriptRoot\res",'-o','compiled.zip')
  Invoke-BuildTool "$Tools\aapt2.exe" @('link','-I',$Platform,'--manifest',"$PSScriptRoot\AndroidManifest.xml",'-A','assets','--java','gen','-o','unsigned.apk','compiled.zip')
  $sources=@(Get-ChildItem "$PSScriptRoot\src",'.\gen' -Recurse -Filter *.java | ForEach-Object {$_.FullName})
  Invoke-BuildTool "$bin\javac.exe" (@('-encoding','UTF-8','--release','8','-classpath',$Platform,'-d','classes')+$sources)
  Invoke-BuildTool "$bin\jar.exe" @('cf','classes.jar','-C','classes','.')
  Invoke-BuildTool "$bin\java.exe" @('-cp',"$Tools\lib\d8.jar",'com.android.tools.r8.D8','--min-api','26','--lib',$Platform,'--output','dex','classes.jar')
  Invoke-BuildTool "$bin\jar.exe" @('uf','unsigned.apk','-C','dex','classes.dex')
  Invoke-BuildTool "$Tools\zipalign.exe" @('-f','4','unsigned.apk','aligned.apk')
  $signer="$Tools\lib\apksigner.jar"
  Invoke-BuildTool "$bin\java.exe" @('-jar',$signer,'sign','--ks',$KeyStore,'--ks-pass','env:DASHBOARD_SIGN_PASS','--key-pass','env:DASHBOARD_SIGN_PASS','--out','signed.apk','aligned.apk')
  Invoke-BuildTool "$bin\java.exe" @('-jar',$signer,'verify','--verbose','--print-certs','signed.apk')
  Invoke-BuildTool "$Tools\zipalign.exe" @('-c','4','signed.apk')
  Copy-Item signed.apk "$target\PC-Dashboard.apk" -Force
} finally {Pop-Location}
