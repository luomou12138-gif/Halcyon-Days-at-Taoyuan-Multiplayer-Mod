param([Parameter(Mandatory)][string]$Dest,[string]$Dotnet='dotnet.exe',[switch]$Preview)
$ErrorActionPreference='Stop'
$tool=& $Dotnet --list-sdks|Where-Object {$_ -match '^(6|8)\.'}|Select-Object -Last 1
if($tool -notmatch '^([^\s]+)\s+\[(.+)\]'){throw '.NET SDK 6 or 8 required'}
$csc=Join-Path $Matches[2] ($Matches[1]+'\Roslyn\bincore\csc.dll')
$lib="$env:WINDIR\Microsoft.NET\Framework64\v4.0.30319"
$args1=@('/noconfig','/nostdlib+','/nologo','/deterministic','/target:winexe','/platform:x64','/optimize+','/langversion:latest','/codepage:65001')
foreach($n in @('mscorlib','System','System.Core','System.Windows.Forms','System.Drawing')){$args1+="/reference:$lib\$n.dll"}
$icon=(Resolve-Path -LiteralPath "$PSScriptRoot\..\launcher\app.ico").Path
if(!(Test-Path -LiteralPath $Dest)){New-Item -ItemType Directory -Path $Dest -Force|Out-Null}
$dir=(Resolve-Path -LiteralPath $Dest).Path
$name='Mode.exe'
if($Preview){$args1+='/define:PREVIEW';$name='Preview.exe'}
$args1+=@("/win32icon:$icon","/out:$dir\$name","$PSScriptRoot\Switch.cs")
& $Dotnet $csc @args1
if($LASTEXITCODE){throw 'Mode switch build failed'}
Get-Item -LiteralPath "$dir\$name"|Select-Object Name,Length

