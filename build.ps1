param([string]$Output = 'publish', [string]$Version = '271.0.1')
$ErrorActionPreference = 'Stop'
if ($Version -notmatch '^[1-9][0-9]{0,4}\.[0-9]{1,5}\.[0-9]{1,5}$') { throw 'Ожидается числовая версия X.Y.Z.' }
Set-Location $PSScriptRoot
$tools = Join-Path $PSScriptRoot 'Source/Tools'
New-Item $tools -ItemType Directory -Force | Out-Null
function Get-Pinned([string]$name,[string]$uri,[string]$sha) {
    $out = Join-Path $tools $name
    if (Test-Path -LiteralPath $out) {
        if ((Get-FileHash -LiteralPath $out -Algorithm SHA256).Hash -ieq $sha) { return }
        throw "Локальный $name не прошёл SHA-256. Ничего не перезаписано."
    }
    $temp = "$out.$([guid]::NewGuid().ToString('N')).tmp"
    try {
        Invoke-WebRequest -UseBasicParsing -Uri $uri -OutFile $temp
        if ((Get-FileHash -LiteralPath $temp -Algorithm SHA256).Hash -ine $sha) { throw "SHA-256 $name не совпал." }
        Move-Item -LiteralPath $temp -Destination $out
    } finally { Remove-Item -LiteralPath $temp -Force -ErrorAction SilentlyContinue }
}
Get-Pinned 'me3-windows-amd64.zip' 'https://github.com/garyttierney/me3/releases/download/v0.13.0/me3-windows-amd64.zip' 'a8b693c574106f20532ab1e8b58b2452f37370679b938a884fe75f87f9b68c2b'
Get-Pinned 'PresentMon-x64.exe' 'https://github.com/GameTechDev/PresentMon/releases/download/v2.3.1/PresentMon-2.3.1-x64.exe' '364e5d98d4d134bd54dd25c22ed2ca2f4883f8bc3ed6502bee0c151e3436d30c'
python scripts/pack_ui.py
if ($LASTEXITCODE -ne 0) { throw 'Не удалось собрать WebView2 UI.' }
dotnet publish Source/EldenRingLauncher.csproj -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true "-p:Version=$Version" -o $Output
if ($LASTEXITCODE -ne 0) { throw 'Не удалось собрать Windows x64.' }
