param([string]$OutputDirectory = 'dist')

$ErrorActionPreference='Stop'
function Invoke-FalaSigning([string]$Path) {
    if (!$env:FALA_SIGN_THUMBPRINT) {return}
    $cert=Get-Item -LiteralPath "Cert:\CurrentUser\My\$env:FALA_SIGN_THUMBPRINT"
    $result=Set-AuthenticodeSignature -FilePath $Path -Certificate $cert -HashAlgorithm SHA256
    if ($result.Status -ne 'Valid'){throw 'Signing failed'}
}
Set-Location $PSScriptRoot
$version=([xml](Get-Content Fala/Fala.csproj -Raw)).Project.PropertyGroup.Version
$outputPath = $ExecutionContext.SessionState.Path.GetUnresolvedProviderPathFromPSPath($OutputDirectory)
$player = Join-Path $outputPath 'Fala.exe'
$installer = Join-Path $outputPath "Fala-$version-x64.msi"
if(!(Test-Path .tools/wix.exe)){dotnet tool install wix --tool-path .tools --version 5.0.2}
dotnet publish Fala -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -p:EnableCompressionInSingleFile=true -o $outputPath
if($LASTEXITCODE){throw 'Publish failed'}
Invoke-FalaSigning $player
.tools/wix.exe build Setup.wxs -arch x64 -d "Version=$version" -d "PlayerPath=$player" -o $installer
if($LASTEXITCODE){throw 'Installer failed'}
Invoke-FalaSigning $installer
Get-FileHash $player,$installer | ForEach-Object {"$($_.Hash)  $(Split-Path $_.Path -Leaf)"} | Set-Content (Join-Path $outputPath 'SHA256.txt')
