param([string]$Output = "artifacts/win-x64")
$ErrorActionPreference = 'Stop'
Push-Location $PSScriptRoot
try {
    dotnet publish Source/EldenRingLauncher.csproj -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -o $Output
    if ($LASTEXITCODE -ne 0) { throw "dotnet publish: $LASTEXITCODE" }
} finally { Pop-Location }
