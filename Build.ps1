# Build the public Taoyuan Together plugin and, optionally, the launcher and relay.
# Windows PowerShell 5.1 or PowerShell 7, x64. No writes to the game or its saves.
[CmdletBinding()]
param(
    [string]$Runtime,
    [string]$Dotnet='dotnet.exe',
    [string]$Launcher,
    [string]$OutDir=(Join-Path $PSScriptRoot 'dist'),
    [switch]$PluginOnly,
    [switch]$RelayOnly,
    [switch]$SkipRelay,
    [switch]$English,
    [switch]$Download
)
$ErrorActionPreference='Stop'
$base=$PSScriptRoot
$env:DOTNET_CLI_TELEMETRY_OPTOUT=1
$env:DOTNET_NOLOGO=1
$env:DOTNET_CLI_HOME=Join-Path $base '.build'
if(($PluginOnly -or $SkipRelay) -and $RelayOnly){throw 'Choose only one build mode.'}
if(!(Test-Path -LiteralPath $OutDir)){New-Item -ItemType Directory -Path $OutDir -Force|Out-Null}
$OutDir=(Resolve-Path -LiteralPath $OutDir).Path
$tool=& $Dotnet --list-sdks|Where-Object{$_ -match '^(6|8)\.'}|Select-Object -Last 1
if($tool -notmatch '^([^\s]+)\s+\[(.+)\]'){throw 'Requires a .NET 6 or .NET 8 SDK'}
$csc=Join-Path $Matches[2] ($Matches[1]+'\Roslyn\bincore\csc.dll')
$canBuildRelay=$tool -match '^8\.'
if($RelayOnly -and !$canBuildRelay){throw 'The optional relay requires .NET SDK 8.'}
if($RelayOnly){ & "$base\relay\make.ps1" "$OutDir\relay" $Dotnet;return }
if([string]::IsNullOrWhiteSpace($Runtime)){throw 'Pass -Runtime with your TYCoopRuntime directory after one successful launch.'}
$game=(Resolve-Path -LiteralPath $Runtime).Path
$b=Join-Path $game 'BepInEx'
if(!(Test-Path -LiteralPath "$b\interop\Assembly-CSharp.dll")){throw 'Missing interop assemblies. Launch once and wait for F2, then exit.'}
foreach($pair in @(
    @('GameAssembly.dll','690F13538891A1752B17A6DC5A456FBEC1DBE1773280D48908883649C3F41A6F'),
    @('-X-_Data\il2cpp_data\Metadata\global-metadata.dat','4A084862CF84E0B234B44F9F44CB0861DC722D550D1A57F58791FB3FB261FF8B')
)){
    if((Get-FileHash -LiteralPath (Join-Path $game $pair[0]) -Algorithm SHA256).Hash -ne $pair[1]){throw 'Unexpected game build. Requires 25930170.'}
}
$refs=@((Get-ChildItem -LiteralPath "$game\dotnet" -Filter '*.dll' | Where-Object Name -Match '^System\.|^netstandard|^mscorlib|^Microsoft\.CSharp|^Microsoft\.Win32').FullName)
$refs+=@((Get-ChildItem -LiteralPath "$b\core" -Filter '*.dll' | Where-Object Name -Match '0Harmony|^BepInEx|^Il2CppInterop\.Runtime|^Il2CppInterop\.Common|^SemanticVersioning').FullName)
$refs+=@((Get-ChildItem -LiteralPath "$b\interop" -Filter '*.dll' | Where-Object Name -Match '^(Unity|Il2Cpp|Assembly-CSharp|com\.rlabrecque|DOTween)').FullName)
$opts=@('/nologo','/target:library','/unsafe','/deterministic','/optimize','/nostdlib+','/langversion:latest','/utf8output','/codepage:65001','/nowarn:1701,1702')
$opts+=@($refs|Where-Object {$_ -notmatch '\.Native.dll$'}|ForEach-Object{'/reference:"'+$_+'"'})
$guard=Join-Path $OutDir 'TaoyuanChestGuard.dll'
$guardOpts=$opts+@('/out:"'+$guard+'"')
$guardOpts+='"'+$base+'\guard\ChestGuard.cs"'
$guardOpts+='"'+$base+'\src\ChestIdentity.cs"'
$guardFile=Join-Path $env:DOTNET_CLI_HOME 'guard.rsp'
if(!(Test-Path -LiteralPath $env:DOTNET_CLI_HOME)){New-Item -ItemType Directory -Path $env:DOTNET_CLI_HOME|Out-Null}
$guardOpts|Set-Content -LiteralPath $guardFile -Encoding utf8
& $Dotnet $csc '/noconfig' "@$guardFile"
if($LASTEXITCODE){throw 'Chest companion build failed'}
Get-FileHash -LiteralPath $guard -Algorithm SHA256
$plugin=Join-Path $OutDir 'TaoyuanTogether.dll'
$opts+=@('/out:"'+$plugin+'"')
$opts+=@((Get-ChildItem -LiteralPath "$base\src" -Filter '*.cs' -File)|ForEach-Object{'"'+$_.FullName+'"'})
$argFile=Join-Path $env:DOTNET_CLI_HOME 'compile.rsp'
if(!(Test-Path -LiteralPath $env:DOTNET_CLI_HOME)){New-Item -ItemType Directory -Path $env:DOTNET_CLI_HOME|Out-Null}
$opts|Set-Content -LiteralPath $argFile -Encoding utf8
& $Dotnet $csc '/noconfig' "@$argFile"
if($LASTEXITCODE){throw 'Plugin build failed'}
Get-FileHash -LiteralPath $plugin -Algorithm SHA256
if($PluginOnly){return}

$tools=Join-Path $base 'tools'
if(!(Test-Path -LiteralPath $tools)){New-Item -ItemType Directory -Path $tools|Out-Null}
$embedded=$null
if($Launcher){$embedded=[Reflection.Assembly]::Load([IO.File]::ReadAllBytes((Resolve-Path -LiteralPath $Launcher).Path))}
function Get-VerifiedRuntimePackage([string]$File,[string]$Resource,[string]$Hash,[string]$Uri){
    $path=Join-Path $tools $File
    if(!(Test-Path -LiteralPath $path)){
        $tmp=$path+'.'+[Guid]::NewGuid().ToString('N')+'.tmp'
        try{
            if($embedded){
                $s=$embedded.GetManifestResourceStream($Resource)
                if(!$s){throw 'Resource missing. Supply the original release launcher.'}
                try{
                    $dst=[IO.File]::Open($tmp,[IO.FileMode]::CreateNew,[IO.FileAccess]::Write,[IO.FileShare]::None)
                    try{$s.CopyTo($dst)}finally{$dst.Dispose()}
                }finally{$s.Dispose()}
            }elseif($Download){
                Invoke-WebRequest -UseBasicParsing -Uri $Uri -OutFile $tmp
            }else{throw "Missing $File. Supply -Launcher or -Download, or provide the zip in tools."}
            if((Get-FileHash -LiteralPath $tmp -Algorithm SHA256).Hash -ne $Hash){throw "Archive checksum mismatch: $File"}
            [IO.File]::Move($tmp,$path)
        }finally{if([IO.File]::Exists($tmp)){[IO.File]::Delete($tmp)}}
    }
    if((Get-FileHash -LiteralPath $path -Algorithm SHA256).Hash -ne $Hash){throw "Archive checksum mismatch: $File"}
}
Get-VerifiedRuntimePackage 'bep.zip' 'bep' '0DB23E255F957D8C8E1EB5FA4C3A02487B14B9440EB2864ABF30E9EC76CA1F60' 'https://builds.bepinex.dev/projects/bepinex_be/794/BepInEx-Unity.IL2CPP-win-x64-6.0.0-be.794%2B54792c7.zip'
Get-VerifiedRuntimePackage 'unitybase.zip' 'unity-base' '3CFDE1613715C966CB8084087C37081ED5896871B39194D45A907A69DD7DA9E5' 'https://unity.bepinex.dev/libraries/2021.3.45.zip'
& "$base\launcher\make.ps1" -Dest $OutDir -Dotnet $Dotnet -Tools $tools -Plugin $plugin -English:$English
Get-FileHash -LiteralPath "$OutDir\TaoyuanTogether.exe" -Algorithm SHA256
if(!$SkipRelay -and $canBuildRelay){
    & "$base\relay\make.ps1" -Dest "$OutDir\relay" -Dotnet $Dotnet
    Get-FileHash -LiteralPath "$OutDir\relay\TaoyuanRelay.dll" -Algorithm SHA256
}elseif(!$SkipRelay){Write-Host 'Plugin and launcher ready. Optional relay omitted (requires .NET SDK 8).'}

