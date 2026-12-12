$ErrorActionPreference = 'Stop'
$root = [System.IO.Path]::GetFullPath((Join-Path $PSScriptRoot '..'))
$exe = Join-Path $root 'dist\ADBKeyMap\ADBKeyMap.exe'
if (-not (Test-Path $exe)) {
    throw "未找到 $exe，请先运行 scripts\build.ps1"
}
Start-Process $exe