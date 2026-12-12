param(
    [string]$Serial,
    [int]$X = -1,
    [int]$Y = -1,
    [int]$Count = 1,
    [int]$Interval = 100
)

$ErrorActionPreference = 'Stop'
$root = [System.IO.Path]::GetFullPath((Join-Path $PSScriptRoot '..'))
$dotnet = Join-Path $root 'tools\dotnet\dotnet.exe'
if (-not (Test-Path $dotnet)) {
    $cmd = Get-Command dotnet -ErrorAction SilentlyContinue
    if (-not $cmd) { throw '未找到 .NET SDK。' }
    $dotnet = $cmd.Source
}

$adb = Join-Path $root 'tools\platform-tools\adb.exe'
if (-not (Test-Path $adb)) { throw '未找到 tools\platform-tools\adb.exe，请先运行 scripts\setup-adb.ps1。' }
if (-not $Serial) {
    $Serial = (& $adb devices | Select-String 'device$' | Select-Object -First 1) -replace '\s+device$', ''
}
if (-not $Serial) { throw '没有在线设备。' }

$screenshot = Join-Path $root ('artifacts\verify\android-{0:yyyyMMdd-HHmmss}.png' -f (Get-Date))
$arguments = @(
    'run', '--project', (Join-Path $root 'tools\KeyMapADB.Verify\KeyMapADB.Verify.csproj'), '--',
    '--adb', $adb, '--serial', $Serial, '--screenshot', $screenshot
)
if ($X -ge 0 -and $Y -ge 0) {
    $arguments += @('--x', $X, '--y', $Y, '--count', $Count, '--interval', $Interval)
}

& $dotnet @arguments
exit $LASTEXITCODE