param([Parameter(Mandatory)][string]$Dest,[string]$Dotnet='dotnet.exe',[string]$Tools=(Join-Path $PSScriptRoot '..\tools'),[string]$Plugin=(Join-Path $PSScriptRoot '..\TaoyuanTogether.dll'),[switch]$Preview,[switch]$English)
$ErrorActionPreference='Stop'
$here=$PSScriptRoot
$framework="$env:WINDIR\Microsoft.NET\Framework64\v4.0.30319"
$tool=& $Dotnet --list-sdks|Where-Object{$_ -match '^(6|8)\.'}|Select-Object -Last 1
if($tool -notmatch '^([^\s]+)\s+\[(.+)\]'){throw '.NET SDK 6 or 8 required'}
$csc=Join-Path $Matches[2] ($Matches[1]+'\Roslyn\bincore\csc.dll')
if((Get-FileHash -LiteralPath "$Tools\bep.zip").Hash -ne '0DB23E255F957D8C8E1EB5FA4C3A02487B14B9440EB2864ABF30E9EC76CA1F60'){throw 'BepInEx checksum'}
if((Get-FileHash -LiteralPath "$Tools\unitybase.zip").Hash -ne '3CFDE1613715C966CB8084087C37081ED5896871B39194D45A907A69DD7DA9E5'){throw 'Unity base checksum'}
if((Get-Content -LiteralPath "$here\files.txt").Count -ne 162){throw 'manifest length'}
if(!(Test-Path -LiteralPath $Dest)){New-Item -ItemType Directory -Path $Dest|Out-Null}
$Dest=(Resolve-Path -LiteralPath $Dest).Path
$args1=@('/noconfig','/nostdlib+','/nologo','/deterministic','/target:winexe','/platform:x64','/optimize+','/langversion:latest','/codepage:65001')
foreach($n in @('mscorlib','System','System.Core','System.IO.Compression','System.IO.Compression.FileSystem','System.Windows.Forms','System.Drawing')){$args1+="/reference:$framework\$n.dll"}
$lang='zh'
$guide='help.txt'
$args1+='/define:TY_LAUNCHER'
if($English){$lang='en';$guide='help.en.txt';$args1+='/define:TY_ENGLISH'}
$args1+=@("/resource:$here\notice.$lang.txt,notice","$here\..\src\LocalText.cs")
$args1+=@("/resource:$Tools\bep.zip,bep","/resource:$Tools\unitybase.zip,unity-base","/resource:$Plugin,plugin","/resource:$(Join-Path $Dest 'TaoyuanChestGuard.dll'),guard","/resource:$here\files.txt,game-files","/resource:$here\$guide,help","/win32icon:$here\app.ico")
if($Preview){$args1+='/define:PREVIEW'}
$name='TaoyuanTogether.exe'
$args1+=@("/out:$Dest\$name","$here\Installer.cs","$here\GuardInstall.cs","$here\Window.cs","$here\LicenseSurface.cs","$here\..\src\SupportPage.cs")
& $Dotnet $csc @args1
if($LASTEXITCODE){throw 'launcher compile error'}
Get-Item -LiteralPath "$Dest\$name" | Select-Object Name,Length
