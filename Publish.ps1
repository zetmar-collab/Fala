$ErrorActionPreference='Stop'
function Invoke-FalaSigning([string]$Path) {
    if (!$env:FALA_SIGN_THUMBPRINT) {return}
    $cert=Get-Item -LiteralPath "Cert:\CurrentUser\My\$env:FALA_SIGN_THUMBPRINT"
    $result=Set-AuthenticodeSignature -FilePath $Path -Certificate $cert -HashAlgorithm SHA256
    if ($result.Status -ne 'Valid'){throw 'Signing failed'}
}
Set-Location $PSScriptRoot
$version=([xml](Get-Content Fala/Fala.csproj -Raw)).Project.PropertyGroup.Version
if(!(Test-Path .tools/wix.exe)){dotnet tool install wix --tool-path .tools --version 5.0.2}
dotnet publish Fala -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -p:EnableCompressionInSingleFile=true -o dist
if($LASTEXITCODE){throw 'Publish failed'}
Invoke-FalaSigning dist/Fala.exe
.tools/wix.exe build Setup.wxs -arch x64 -d Version=$version -o "dist/Fala-$version-x64.msi"
if($LASTEXITCODE){throw 'Installer failed'}
Invoke-FalaSigning "dist/Fala-$version-x64.msi"
Get-FileHash dist/Fala.exe,"dist/Fala-$version-x64.msi" | ForEach-Object {"$($_.Hash)  $(Split-Path $_.Path -Leaf)"} | Set-Content dist/SHA256.txt
