param(
    [string]$Destination = (Join-Path $PSScriptRoot '..\tools')
)

$ErrorActionPreference = 'Stop'
$Destination = [System.IO.Path]::GetFullPath($Destination)
$zip = Join-Path $Destination 'platform-tools.zip'
$target = Join-Path $Destination 'platform-tools'

Write-Host "下载 Android Platform-Tools 到 $Destination ..."
New-Item -ItemType Directory -Force -Path $Destination | Out-Null
Invoke-WebRequest -Uri 'https://dl.google.com/android/repository/platform-tools-latest-windows.zip' `
    -OutFile $zip -UseBasicParsing
Expand-Archive -Path $zip -DestinationPath $Destination -Force
Remove-Item $zip -Force

$adb = Join-Path $target 'adb.exe'
if (-not (Test-Path $adb)) {
    throw "解压后未找到 $adb"
}

& $adb version
Write-Host "ADB 已安装：$adb"