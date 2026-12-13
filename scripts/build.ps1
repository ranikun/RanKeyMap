param(
    [string]$Configuration = 'Release',
    [string]$Runtime = 'win-x64',
    [switch]$SkipTests
)

$ErrorActionPreference = 'Stop'
$root = [System.IO.Path]::GetFullPath((Join-Path $PSScriptRoot '..'))
$out = Join-Path $root 'dist\ADBKeyMap'
$zip = Join-Path $root 'dist\ADBKeyMap-win-x64.zip'

function Find-Dotnet {
    $candidates = @(
        (Join-Path $root 'tools\dotnet\dotnet.exe'),
        (Join-Path $env:ProgramFiles 'dotnet\dotnet.exe')
    )
    if ($env:DOTNET_ROOT) {
        $candidates = @((Join-Path $env:DOTNET_ROOT 'dotnet.exe')) + $candidates
    }

    foreach ($candidate in $candidates) {
        if ($candidate -and (Test-Path $candidate)) { return $candidate }
    }

    $command = Get-Command dotnet -ErrorAction SilentlyContinue
    if ($command) { return $command.Source }
    throw '未找到 .NET SDK。请安装 .NET 8 SDK，或运行 scripts\setup-dotnet.ps1（若提供）。'
}

$dotnet = Find-Dotnet
$web = Join-Path $root 'web'
if (-not (Test-Path (Join-Path $web 'node_modules'))) {
    Write-Host '安装前端依赖 ...'
    & npm --prefix $web install --no-audit --no-fund
    if ($LASTEXITCODE -ne 0) { throw '前端依赖安装失败。' }
}

Write-Host '构建 React + Arco UI ...'
& npm --prefix $web run build
if ($LASTEXITCODE -ne 0) { throw '前端构建失败。' }
if (-not (Test-Path (Join-Path $web 'dist\index.html'))) { throw '前端构建产物缺失：web\dist\index.html。' }

Write-Host '运行前端测试 ...'
& npm --prefix $web test
if ($LASTEXITCODE -ne 0) { throw '前端测试失败。' }

$platformTools = Join-Path $root 'tools\platform-tools'
if (-not (Test-Path (Join-Path $platformTools 'adb.exe'))) {
    Write-Host '未找到 tools\platform-tools，先下载 ADB ...'
    & (Join-Path $PSScriptRoot 'setup-adb.ps1') -Destination (Join-Path $root 'tools')
}

if (Get-Process ADBKeyMap -ErrorAction SilentlyContinue) {
    throw 'ADBKeyMap 正在运行。请先退出程序再构建，避免发布文件被锁定。'
}

$env:DOTNET_CLI_TELEMETRY_OPTOUT = '1'
$env:DOTNET_SKIP_FIRST_TIME_EXPERIENCE = '1'

Write-Host '还原并构建 ...'
& $dotnet build (Join-Path $root 'KeyMapADB.sln') -c $Configuration -v minimal
if ($LASTEXITCODE -ne 0) { throw '构建失败。' }

if (-not $SkipTests) {
    Write-Host '运行单元测试 ...'
    & $dotnet test (Join-Path $root 'tests\KeyMapADB.Core.Tests\KeyMapADB.Core.Tests.csproj') `
        -c $Configuration -v minimal
    if ($LASTEXITCODE -ne 0) { throw '单元测试失败。' }
}

if (Test-Path $out) { Remove-Item $out -Recurse -Force }
Write-Host "发布自包含版本到 $out ..."
& $dotnet publish (Join-Path $root 'src\KeyMapADB\KeyMapADB.csproj') `
    -c $Configuration -r $Runtime --self-contained true `
    -p:PublishReadyToRun=false -p:DebugType=none -o $out
if ($LASTEXITCODE -ne 0) { throw '发布失败。' }

$toastOut = Join-Path $out 'Toast'
Write-Host "发布 WinUI 3 全局轻提示到 $toastOut ..."
& $dotnet publish (Join-Path $root 'src\KeyMapADB.Toast\KeyMapADB.Toast.csproj') `
    -c $Configuration -r $Runtime --self-contained true `
    -p:WindowsAppSDKSelfContained=true -p:WindowsPackageType=None `
    -p:PublishReadyToRun=false -p:DebugType=none -o $toastOut
if ($LASTEXITCODE -ne 0) { throw 'WinUI 3 轻提示发布失败。' }
if (-not (Test-Path (Join-Path $toastOut 'KeyMapADB.Toast.exe'))) {
    throw 'WinUI 3 轻提示产物缺失：Toast\KeyMapADB.Toast.exe。'
}

Copy-Item $platformTools (Join-Path $out 'platform-tools') -Recurse -Force
Copy-Item (Join-Path $root 'README.md') $out -Force
Copy-Item (Join-Path $root 'LICENSE') $out -Force
Copy-Item (Join-Path $root 'THIRD_PARTY_NOTICES.md') $out -Force
Copy-Item (Join-Path $root 'docs') (Join-Path $out 'docs') -Recurse -Force

if (Test-Path $zip) { Remove-Item $zip -Force }
Compress-Archive -Path (Join-Path $out '*') -DestinationPath $zip -CompressionLevel Optimal
Write-Host "完成：$out"
Write-Host "压缩包：$zip"
Write-Host '运行：dist\ADBKeyMap\ADBKeyMap.exe (含 Toast\KeyMapADB.Toast.exe)'
