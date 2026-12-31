<#
.SYNOPSIS
Installs Net-Vanguard, opens it, installs it again as an update and uninstalls it, and checks what each step leaves behind.
.DESCRIPTION
Needs administrator rights and a computer without Net-Vanguard, because it removes every block that Net-Vanguard added.
#>
param([Parameter(Mandatory)][string]$Path)

$ErrorActionPreference = 'Stop'
. "$PSScriptRoot/Send-Command.ps1"
$startLimitSeconds = 60
$installer = (Resolve-Path $Path).Path
$program = Join-Path $env:ProgramFiles 'Net-Vanguard'
$app = Join-Path $program 'app\NetVanguard.App.exe'
$shortcut = Join-Path $env:ProgramData 'Microsoft\Windows\Start Menu\Programs\Net-Vanguard.lnk'
$database = Join-Path $env:ProgramData 'NetVanguard\data\netvanguard_stats.db'
$logs = Join-Path $env:ProgramData 'NetVanguard\logs'
$staleFile = Join-Path $program 'app\removed-in-this-version.dll'
$startupTask = 'Net-Vanguard'
$blockedApp = Join-Path $env:SystemRoot 'System32\curl.exe'
$blockedAddress = '203.0.113.5' # Reserved for documentation
$ownRules = 'Net-Vanguard: Block *', 'Net-Vanguard: Site block *'
$otherRule = 'Net-Vanguard check: a rule the user made'

if ((Test-Path $program) -or (Get-Process 'NetVanguard.*')) { throw 'Net-Vanguard is already on this computer.' }

function Assert([bool]$Condition, [string]$Problem) { if (-not $Condition) { throw $Problem } }

function Invoke-Setup([string]$Program, [string]$Log) {
    $setup = Start-Process $Program '/VERYSILENT', '/SUPPRESSMSGBOXES', '/NORESTART', "/LOG=`"$Log`"" -PassThru
    $null = $setup.Handle # Keeps the exit code readable
    # Not -Wait, which would also wait for programs that setup started.
    if (-not $setup.WaitForExit(180000)) { throw "$Program did not finish." }
    if ($setup.ExitCode -ne 0) { Get-Content $Log -Tail 60 | Write-Host; throw "$Program failed with exit code $($setup.ExitCode)." }
}

function Open-App {
    $process = Start-Process $app -PassThru
    $clock = [Diagnostics.Stopwatch]::StartNew()
    while ($true) {
        if ($process.HasExited) { throw "The app closed by itself with exit code $($process.ExitCode)." }
        try { Send-Command GetLimits; break }
        catch [TimeoutException] { if ($clock.Elapsed.TotalSeconds -gt $startLimitSeconds) { throw 'The app did not start its service.' } }
    }
    $process.Refresh()
    Assert ($process.MainWindowHandle -ne 0) 'The app opened no window.'
}

function Get-OwnRules { @(Get-NetFirewallRule -DisplayName $ownRules -ErrorAction SilentlyContinue) }

$folder = Join-Path ([IO.Path]::GetTempPath()) "net-vanguard-setup-$([guid]::NewGuid())"
New-Item $folder -ItemType Directory | Out-Null
try {
    Invoke-Setup $installer "$folder\install.txt"
    Assert (Test-Path $shortcut) 'There is no Start menu shortcut.'
    Open-App
    Write-Host 'Installed, and the app opened and started its service.'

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
    Open-App
    Write-Host 'Updated while the app was open. The blocks and the data were kept.'

    Invoke-Setup "$program\unins000.exe" "$folder\uninstall.txt"
    # The uninstaller continues from a temporary copy of itself, which deletes the folder last.
    $clock = [Diagnostics.Stopwatch]::StartNew()
    while ((Test-Path $program) -and $clock.Elapsed.TotalSeconds -lt 60) { Start-Sleep 1 }
    Assert (-not (Test-Path $program)) "Uninstalling left files: $(Get-ChildItem $program -Recurse -Name | Select-Object -First 10)"
    Assert (-not (Get-Process 'NetVanguard.*')) 'Uninstalling left the app or its service running.'
    Assert ((Get-OwnRules).Count -eq 0) 'Uninstalling left blocks in Windows Firewall.'
    Assert (-not (Get-ScheduledTask $startupTask -ErrorAction SilentlyContinue)) 'Uninstalling left the startup task.'
    Assert (-not (Test-Path $shortcut)) 'Uninstalling left the Start menu shortcut.'
    Assert ([bool](Get-NetFirewallRule -DisplayName $otherRule -ErrorAction SilentlyContinue)) 'Uninstalling removed a rule that Net-Vanguard did not add.'
    Assert (Test-Path $database) 'Uninstalling without asking deleted the data.'
    Write-Host 'Uninstalled. Nothing was left except the data, which the user is asked about.'
}
catch {
    Get-Content "$logs\*", "$folder\*.txt" -Tail 40 -ErrorAction SilentlyContinue | Write-Host
    throw
}
finally {
    Get-NetFirewallRule -DisplayName $otherRule -ErrorAction SilentlyContinue | Remove-NetFirewallRule
    Remove-Item $folder -Recurse -Force -ErrorAction SilentlyContinue
}
