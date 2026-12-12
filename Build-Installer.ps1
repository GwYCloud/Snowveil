$ErrorActionPreference = 'Stop'
$root = $PSScriptRoot
$publish = Join-Path $root 'publish'
$installer = Join-Path (Split-Path -Parent $root) 'installers'
$issc = @(
    "${env:ProgramFiles(x86)}\Inno Setup 6\ISCC.exe",
    "${env:ProgramFiles}\Inno Setup 6\ISCC.exe",
    "${env:LOCALAPPDATA}\Programs\Inno Setup 6\ISCC.exe"
) | Where-Object { Test-Path -LiteralPath $_ } | Select-Object -First 1
if (-not $issc) { throw '找不到 Inno Setup 6 的 ISCC.exe。' }

Push-Location $root
try {
    dotnet publish .\ZenSnow.csproj -c Release -r win-x64 --self-contained true `
        -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true `
        -p:EnableCompressionInSingleFile=true -o .\publish -v minimal
    if ($LASTEXITCODE -ne 0) { throw 'Snowveil 发布失败。' }
    New-Item -ItemType Directory -Path $installer -Force | Out-Null
    & $issc .\Snowveil.iss
    if ($LASTEXITCODE -ne 0) { throw '安装包构建失败。' }
    $setup = Get-ChildItem -LiteralPath $installer -Filter 'Snowveil-Setup-*.exe' |
        Sort-Object LastWriteTime -Descending | Select-Object -First 1
    if (-not $setup) { throw '没有找到生成的安装包。' }
    Write-Host "INSTALLER=$($setup.FullName)"
    Write-Host "SHA256=$((Get-FileHash -LiteralPath $setup.FullName -Algorithm SHA256).Hash)"
}
finally { Pop-Location }
