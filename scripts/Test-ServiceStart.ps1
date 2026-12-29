<#
.SYNOPSIS
Starts the built service, checks that it answers and records traffic, then asks it to stop.
.DESCRIPTION
Unit tests never run the service itself, so they cannot notice a package that stops it from starting.
Recording traffic needs administrator rights. Without them, that part is skipped with a warning.
#>
param(
    [Parameter(Mandatory)][string]$Path,
    [string]$PipePrefix = 'NetVanguard'
)

$ErrorActionPreference = 'Stop'
$startLimitSeconds = 30
$trafficLimitSeconds = 60
$stopLimitSeconds = 15
$commands = @{ GetLimits = 5; Shutdown = 7 } # The CommandType values

# Without this, the check could talk to, and stop, a service that is already in use.
# Listing the pipes leaves that service undisturbed, while Test-Path would connect to it.
if ([IO.Directory]::GetFiles('\\.\pipe\') -contains "\\.\pipe\${PipePrefix}_CommandPipe") { throw 'A Net-Vanguard service is already running. Close it first.' }

$folder = Join-Path ([IO.Path]::GetTempPath()) "net-vanguard-check-$([guid]::NewGuid())"
$logs = Join-Path $folder 'logs'
$errors = Join-Path $folder 'errors.txt'
New-Item $folder -ItemType Directory | Out-Null

function Assert-Running {
    if ($service.HasExited) { throw "The service closed by itself with exit code $($service.ExitCode)." }
}

function Send-Command([string]$Name) {
    $pipe = [IO.Pipes.NamedPipeClientStream]::new('.', "${PipePrefix}_CommandPipe", 'InOut')
    try {
        $pipe.Connect(1000)
        $writer = [IO.StreamWriter]::new($pipe)
        $writer.WriteLine((@{ Command = $commands[$Name]; Payload = '' } | ConvertTo-Json -Compress))
        $writer.Flush()
        $reply = [IO.StreamReader]::new($pipe).ReadLine() | ConvertFrom-Json
    }
    finally { $pipe.Dispose() }
    if (-not $reply.Success) { throw "The service refused ${Name}: $($reply.ErrorMessage)" }
}

function Get-RecordedBytes {
    $pipe = [IO.Pipes.NamedPipeClientStream]::new('.', "${PipePrefix}_TrafficPipe", 'In')
    try {
        $pipe.Connect(5000)
        $update = [IO.StreamReader]::new($pipe).ReadToEnd() | ConvertFrom-Json
    }
    finally { $pipe.Dispose() }
    ($update.Applications | Measure-Object BytesReceived -Sum).Sum
}

$service = Start-Process $Path "--FileLogging:Directory=`"$logs`"", "--Storage:Directory=`"$folder\data`"" `
    -PassThru -WindowStyle Hidden -RedirectStandardError $errors
$null = $service.Handle # Keeps the exit code readable after the service has closed
try {
    $clock = [Diagnostics.Stopwatch]::StartNew()
    while ($true) {
        Assert-Running
        try { Send-Command GetLimits; break }
        catch [TimeoutException] { if ($clock.Elapsed.TotalSeconds -gt $startLimitSeconds) { throw } }
    }
    Write-Host 'The service started and answered a command.'

    $user = [Security.Principal.WindowsPrincipal][Security.Principal.WindowsIdentity]::GetCurrent()
    if ($user.IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)) {
        $clock.Restart()
        while ($true) {
            Assert-Running
            Invoke-WebRequest 'https://github.com' -UseBasicParsing -TimeoutSec 10 -ErrorAction SilentlyContinue | Out-Null
            $bytes = Get-RecordedBytes
            if ($bytes -gt 0) { break }
            if ($clock.Elapsed.TotalSeconds -gt $trafficLimitSeconds) { throw 'The service recorded no traffic.' }
            Start-Sleep 1
        }
        Write-Host "The service recorded $bytes received bytes."
    }
    else { Write-Warning 'Not running as administrator, so recording traffic was not checked.' }

    Send-Command Shutdown
    if (-not $service.WaitForExit($stopLimitSeconds * 1000)) { throw 'The service did not stop when asked.' }
    if ($service.ExitCode -ne 0) { throw "The service stopped with exit code $($service.ExitCode)." }
    Write-Host 'The service stopped when asked.'
}
catch {
    if (-not $service.HasExited) { $service.Kill(); $service.WaitForExit() }
    Get-Content $errors, "$logs\*" -ErrorAction SilentlyContinue | Select-Object -First 60 | Write-Host
    throw
}
finally { Remove-Item $folder -Recurse -Force -ErrorAction SilentlyContinue }
