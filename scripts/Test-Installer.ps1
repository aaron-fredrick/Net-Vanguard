<#
.SYNOPSIS
Installs Net-Vanguard, updates it, uninstalls it and installs it again, and checks what each step leaves behind.
.DESCRIPTION
Needs administrator rights and a computer without Net-Vanguard, because it removes every block that Net-Vanguard added, and its data.
#>
param([Parameter(Mandatory)][string]$Path)

$ErrorActionPreference = 'Stop'
. "$PSScriptRoot/Check-Helpers.ps1"
$installer = (Resolve-Path $Path).Path
$program = Join-Path $env:ProgramFiles 'Net-Vanguard'
$app = Join-Path $program 'app\NetVanguard.App.exe'
$shortcut = Join-Path $env:ProgramData 'Microsoft\Windows\Start Menu\Programs\Net-Vanguard.lnk'
$defaultDataFolder = Join-Path $env:ProgramData 'NetVanguard'
$chosenFolder = Join-Path $env:SystemDrive 'Net-Vanguard check'
$dataFolder = Join-Path $chosenFolder 'NetVanguard' # Setup adds its own folder
$database = Join-Path $dataFolder 'data\netvanguard_stats.db'
$settingsKey = 'HKLM:\Software\Net-Vanguard'
$staleFile = Join-Path $program 'app\removed-in-this-version.dll'
$startupTask = 'Net-Vanguard'
$blockedApp = Join-Path $env:SystemRoot 'System32\curl.exe'
$blockedAddress = '203.0.113.5' # Reserved for documentation
$otherRule = 'Net-Vanguard check: a rule the user made'

if ((Test-Path $program) -or (Test-Path $defaultDataFolder) -or (Test-Path $chosenFolder) -or (Get-Process 'NetVanguard.*')) { throw 'Net-Vanguard is already on this computer.' }

function Invoke-Setup([string]$Program, [string]$Log, [string[]]$Options = @()) {
    $setup = Start-Process $Program (@('/VERYSILENT', '/SUPPRESSMSGBOXES', '/NORESTART', "/LOG=`"$Log`"") + $Options) -PassThru
    $null = $setup.Handle # Keeps the exit code readable
    # Not -Wait, which would also wait for programs that setup started.
    if (-not $setup.WaitForExit(180000)) { throw "$Program did not finish." }
    if ($setup.ExitCode -ne 0) { Get-Content $Log -Tail 60 | Write-Host; throw "$Program failed with exit code $($setup.ExitCode)." }
}

function Uninstall([string]$Log, [string[]]$Options = @()) {
    Invoke-Setup "$program\unins000.exe" $Log $Options
    # The uninstaller continues from a temporary copy of itself, which deletes the folder last.
    $clock = [Diagnostics.Stopwatch]::StartNew()
    while ((Test-Path $program) -and $clock.Elapsed.TotalSeconds -lt 60) { Start-Sleep 1 }
    if (Test-Path $program) { throw "Uninstalling left files: $(Get-ChildItem $program -Recurse -Name | Select-Object -First 10)" }
    Assert (-not (Get-Process 'NetVanguard.*')) 'Uninstalling left the app or its service running.'
}

$folder = Join-Path ([IO.Path]::GetTempPath()) "net-vanguard-setup-$([guid]::NewGuid())"
New-Item $folder -ItemType Directory | Out-Null
try {
    $refused = Start-Process $installer '/VERYSILENT', '/SUPPRESSMSGBOXES', '/DATADIR="\\server\share"' -PassThru -Wait
    Assert ($refused.ExitCode -ne 0 -and -not (Test-Path $program)) 'Setup accepted a network folder for the data.'

    Invoke-Setup $installer "$folder\install.txt" "/DATADIR=`"$chosenFolder`""
    Assert (Test-Path $shortcut) 'There is no Start menu shortcut.'
    Open-App $app | Out-Null
    Assert ((Test-Path $database) -and -not (Test-Path $defaultDataFolder)) 'The data is not in the chosen folder.'
    Write-Host 'Installed. The app opened, started its service and used the chosen data folder.'

    Send-Command SetApplicationBlocked @{ ExecutablePath = $blockedApp; Blocked = $true }
    Send-Command SetEndpointBlocked @{ Target = $blockedAddress; Blocked = $true }
    Assert ((Get-OwnRules).Count -eq 4) 'The test blocks were not added.'
    New-NetFirewallRule -DisplayName $otherRule -Direction Outbound -Action Block -RemoteAddress $blockedAddress | Out-Null
    schtasks.exe /Create /TN $startupTask /TR "'$app' --background" /SC ONLOGON /F | Out-Null
    Set-Content $staleFile ''

    Invoke-Setup $installer "$folder\update.txt"
    Assert (-not (Get-Process 'NetVanguard.*')) 'The update left the earlier version running.'
    Assert (-not (Test-Path $staleFile)) 'The update kept a file that the new version does not have.'
    Assert ((Get-OwnRules).Count -eq 4) 'The update changed the blocks.'
    Assert (Test-Path $database) 'The update removed the data.'
    Open-App $app | Out-Null
    Write-Host 'Updated while the app was open. The blocks and the data were kept.'

    Uninstall "$folder\uninstall.txt"
    Assert ((Get-OwnRules).Count -eq 0) 'Uninstalling left blocks in Windows Firewall.'
    Assert (-not (Get-ScheduledTask $startupTask -ErrorAction SilentlyContinue)) 'Uninstalling left the startup task.'
    Assert (-not (Test-Path $shortcut)) 'Uninstalling left the Start menu shortcut.'
    Assert ([bool](Get-NetFirewallRule -DisplayName $otherRule -ErrorAction SilentlyContinue)) 'Uninstalling removed a rule that Net-Vanguard did not add.'
    Assert (Test-Path $database) 'Uninstalling without asking deleted the data.'
    Write-Host 'Uninstalled. Nothing was left except the data.'

    Invoke-Setup $installer "$folder\reinstall.txt"
    Open-App $app | Out-Null
    Assert (-not (Test-Path $defaultDataFolder)) 'Installing again did not find the data that was kept.'
    Uninstall "$folder\uninstall-all.txt" '/DELETEDATA'
    Assert (-not (Test-Path $dataFolder)) 'Uninstalling did not delete the data when asked.'
    Assert (-not (Test-Path $settingsKey)) 'Uninstalling left its registry key.'
    Write-Host 'Installed again with the same data, and uninstalled with everything deleted.'
}
catch {
    Get-Content "$dataFolder\logs\*", "$folder\*.txt" -Tail 40 -ErrorAction SilentlyContinue | Write-Host
    throw
}
finally {
    Get-NetFirewallRule -DisplayName $otherRule -ErrorAction SilentlyContinue | Remove-NetFirewallRule
    Remove-Item $folder -Recurse -Force -ErrorAction SilentlyContinue
}
