param([Parameter(Mandatory)][string]$Dest,[string]$Dotnet="dotnet.exe")
$ErrorActionPreference="Stop"
$here=$PSScriptRoot
$tool=& $Dotnet --list-sdks|Where-Object{$_ -match '^8\.'}|Select-Object -Last 1
if($tool -notmatch '^([^\s]+)\s+\[(.+)\]'){throw '.NET SDK 8 required'}
$csc=Join-Path $Matches[2] ($Matches[1]+'\Roslyn\bincore\csc.dll')
$lib=Get-ChildItem -Path (Join-Path (Split-Path -Parent $Matches[2]) "packs\Microsoft.NETCore.App.Ref\8.*\ref\net8.0") -Directory|Select-Object -Last 1
if(!(Test-Path -LiteralPath $Dest)){New-Item -ItemType Directory -Path $Dest|Out-Null}
$Dest=(Resolve-Path -LiteralPath $Dest).Path
$args1=@('/noconfig','/nostdlib+','/nologo','/deterministic','/target:exe','/platform:anycpu','/optimize+','/langversion:latest','/codepage:65001')
foreach($n in (Get-ChildItem "$($lib.FullName)\*.dll")){$args1+="/reference:$($n.FullName)"}
$args1+=@("/out:$Dest\TaoyuanRelay.dll","$here\Relay.cs","$here\..\src\RelayProtocol.cs")
& $Dotnet $csc @args1
if($LASTEXITCODE){throw 'relay compile error'}
[IO.File]::WriteAllText("$Dest\TaoyuanRelay.runtimeconfig.json",'{"runtimeOptions":{"tfm":"net8.0","rollForward":"LatestMajor","framework":{"name":"Microsoft.NETCore.App","version":"8.0.0"}}}')
Get-Item -LiteralPath "$Dest\TaoyuanRelay.dll"|Select-Object Name,Length
