# Starts the program on empty settings and fails unless its main window is up and it keeps running.
# Windows PowerShell 5.1 (UI Automation is not in PowerShell 7).
#   powershell scripts/check_start.ps1 -Exe <path to LazyScan.exe> [-Seconds 12]
# The program gets its own empty profile folders, so the user's settings are not read or written.
param(
    [Parameter(Mandatory)] [string] $Exe,
    [int] $Seconds = 12
)

$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName UIAutomationClient, UIAutomationTypes

# Controls of the main window that are there on a first start. The dialog of a crash has none of them.
$known = 'ScanButton', 'DeviceList', 'PresetList', 'ImportPhotosButton'

function Find-MainWindowControl([System.Diagnostics.Process] $process) {
    $process.Refresh()
    if ($process.MainWindowHandle -eq 0) { return $null }
    $window = [Windows.Automation.AutomationElement]::FromHandle($process.MainWindowHandle)
    foreach ($id in $known) {
        $condition = New-Object Windows.Automation.PropertyCondition([Windows.Automation.AutomationElement]::AutomationIdProperty, $id)
        if ($window.FindFirst([Windows.Automation.TreeScope]::Descendants, $condition)) { return $id }
    }
    $null
}

$profile = Join-Path ([IO.Path]::GetTempPath()) ('lazyscan-start-' + [guid]::NewGuid().ToString('N'))
New-Item -ItemType Directory (Join-Path $profile 'Roaming'), (Join-Path $profile 'Local') | Out-Null
$saved = @{ APPDATA = $env:APPDATA; LOCALAPPDATA = $env:LOCALAPPDATA; USERPROFILE = $env:USERPROFILE }
$env:APPDATA = Join-Path $profile 'Roaming'
$env:LOCALAPPDATA = Join-Path $profile 'Local'
$env:USERPROFILE = $profile

$process = $null
try {
    $process = Start-Process $Exe -PassThru
    $found = $null
    $deadline = (Get-Date).AddSeconds($Seconds)
    do {
        Start-Sleep -Milliseconds 500
        if ($process.HasExited) { throw "$Exe stopped with exit code $($process.ExitCode) after starting" }
        if (-not $found) { $found = Find-MainWindowControl $process }
    } while ((Get-Date) -lt $deadline)
    if (-not $found) { throw "No control of the main window was found in $Seconds seconds; the window is '$($process.MainWindowTitle)'" }
    Write-Host "started: found $found in '$($process.MainWindowTitle)'"
} finally {
    if ($process -and -not $process.HasExited) {
        [void]$process.CloseMainWindow()
        if (-not $process.WaitForExit(5000)) { $process.Kill(); $process.WaitForExit() }
    }
    $env:APPDATA = $saved.APPDATA
    $env:LOCALAPPDATA = $saved.LOCALAPPDATA
    $env:USERPROFILE = $saved.USERPROFILE
    Remove-Item $profile -Recurse -Force -ErrorAction SilentlyContinue
}
