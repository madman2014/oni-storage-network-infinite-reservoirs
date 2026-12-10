param([Parameter(Mandatory=$true)][string]$ManagedDir,[Parameter(Mandatory=$true)][string]$StorageNetworkDll)
$ErrorActionPreference='Stop'
$csc=Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'
$refs=@('mscorlib.dll','System.dll','System.Core.dll','netstandard.dll','Assembly-CSharp.dll','Assembly-CSharp-firstpass.dll','0Harmony.dll','UnityEngine.dll','UnityEngine.CoreModule.dll','UnityEngine.UI.dll')|ForEach-Object {"/reference:$(Join-Path $ManagedDir $_)"}
New-Item -ItemType Directory -Force "$PSScriptRoot\build"|Out-Null
$args=@('/nologo','/noconfig','/target:library','/optimize+','/nostdlib+','/langversion:5','/codepage:65001',"/out:$PSScriptRoot\build\ReservoirIntegration.dll","/reference:$StorageNetworkDll")+$refs+@(Get-ChildItem "$PSScriptRoot\src\*.cs"|ForEach-Object {$_.FullName})
& $csc $args
if($LASTEXITCODE -ne 0){throw "Compile failed: $LASTEXITCODE"}
