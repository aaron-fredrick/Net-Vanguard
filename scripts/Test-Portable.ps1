<#
.SYNOPSIS
Unpacks the portable zip file, opens the app, and checks that it saves everything in its own folder and can take back its blocks.
.DESCRIPTION
Needs administrator rights and a computer without Net-Vanguard, because it removes every block that Net-Vanguard added.
#>
param([Parameter(Mandatory)][string]$Path)

$ErrorActionPreference = 'Stop'
. "$PSScriptRoot/Check-Helpers.ps1"
$saveLimitSeconds = 20
$stopLimitSeconds = 20
$missingDrive = 'B:'
$otherFolders = (Join-Path $env:ProgramData 'NetVanguard'), (Join-Path $env:LOCALAPPDATA 'NetVanguard')

if ((Test-Path $otherFolders) -contains $true -or (Get-Process 'NetVanguard.*')) { throw 'Net-Vanguard is already on this computer.' }

$folder = Join-Path ([IO.Path]::GetTempPath()) "net vanguard portable $([guid]::NewGuid())"
Expand-Archive $Path $folder
$root = (Get-ChildItem $folder -Directory).FullName
try {
    $app = Open-App (Join-Path $root 'app\NetVanguard.App.exe')
    $clock = [Diagnostics.Stopwatch]::StartNew()
    foreach ($item in 'data\netvanguard_stats.db', 'logs\app.jsonl', 'logs\daemon.jsonl') {
        # The app only starts its log once it knows that the service keeps running.
        while (-not (Test-Path (Join-Path $root $item))) {
            if ($clock.Elapsed.TotalSeconds -gt $saveLimitSeconds) { throw "$item is missing from the portable folder." }
            Start-Sleep 1
        }
    }
    Send-Command SetEndpointBlocked @{ Target = '203.0.113.5'; Blocked = $true } # Reserved for documentation
    Assert ((Get-OwnRules).Count -eq 2) 'The test block was not added.'

    $app.Kill()
    $clock.Restart()
    while (Get-Process 'NetVanguard.*') {
        if ($clock.Elapsed.TotalSeconds -gt $stopLimitSeconds) { throw 'The service kept running without the app.' }
        Start-Sleep 1
    }

    # The data can be on a drive that was unplugged. The blocks must still go.
    Assert (-not (Test-Path "$missingDrive\")) "This check needs $missingDrive to be unused."
    $cleanUpOutput = & (Join-Path $root 'daemon\NetVanguard.Daemon.exe') "--Storage:Directory=$missingDrive\data" "--FileLogging:Directory=$missingDrive\logs" --clean-up 2>&1
    if ($LASTEXITCODE -ne 0) { $cleanUpOutput | Out-String | Write-Host }
    Assert ($LASTEXITCODE -eq 0) 'The clean-up failed without the drive that holds the data.'
    Assert ((Get-OwnRules).Count -eq 0) 'The clean-up left blocks in Windows Firewall.'
    Assert ((Test-Path $otherFolders) -notcontains $true) 'The portable copy saved something outside its own folder.'
    Write-Host 'The portable copy ran, saved everything in its own folder, and took back its block.'
}
catch {
    Get-Content (Join-Path $root 'logs\*') -Tail 40 -ErrorAction SilentlyContinue | Write-Host
    throw
}
finally {
    if ($app -and -not $app.HasExited) { $app.Kill() }
    Remove-Item $folder -Recurse -Force -ErrorAction SilentlyContinue
}
