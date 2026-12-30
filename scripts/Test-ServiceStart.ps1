<#
.SYNOPSIS
Starts the built service, checks that it answers, records traffic, and blocks an app and a site, and limits an upload, then asks it to stop.
.DESCRIPTION
Unit tests never run the service itself, so they cannot notice a package that stops it from starting.
Recording and blocking need administrator rights. Without them, those parts are skipped with a warning.
Blocking needs Windows Firewall to be on. It is tried on a copy of curl, and its rules are removed afterwards.
#>
param(
    [Parameter(Mandatory)][string]$Path,
    [string]$PipePrefix = 'NetVanguard'
)

$ErrorActionPreference = 'Stop'
$startLimitSeconds = 30
$trafficLimitSeconds = 60
$blockLimitSeconds = 90
$stopLimitSeconds = 15
$limitChangeSeconds = 10
$commands = @{ SetLimit = 4; GetLimits = 5; DeleteLimit = 6; Shutdown = 7; SetApplicationBlocked = 8; SetEndpointBlocked = 10 } # The CommandType values
$testSite = 'https://github.com'
$blockedDomain = 'example.com'
$blockedAddress = '1.1.1.1'
$largeFile = 'https://api.nuget.org/v3-flatcontainer/skiasharp.nativeassets.winui/3.119.2/skiasharp.nativeassets.winui.3.119.2.nupkg'

# Without this, the check could talk to, and stop, a service that is already in use.
# Listing the pipes leaves that service undisturbed, while Test-Path would connect to it.
if ([IO.Directory]::GetFiles('\\.\pipe\') -contains "\\.\pipe\${PipePrefix}_CommandPipe") { throw 'A Net-Vanguard service is already running. Close it first.' }

# GetFullPath expands a short name such as RUNNER~1, which a firewall rule would not match.
$folder = Join-Path ([IO.Path]::GetFullPath([IO.Path]::GetTempPath())) "net-vanguard-check-$([guid]::NewGuid())"
$logs = Join-Path $folder 'logs'
$errors = Join-Path $folder 'errors.txt'
$testApp = Join-Path $folder 'nv-check.exe'
$siteRulePrefix = 'Net-Vanguard: Site block '
$uploadSite = 'https://speed.cloudflare.com/__up' # Made for speed tests
$uploadLimit = 100000 # Bytes per second
$curl = Join-Path $env:SystemRoot 'System32\curl.exe'
New-Item $folder -ItemType Directory | Out-Null

function Assert-Running {
    if ($service.HasExited) { throw "The service closed by itself with exit code $($service.ExitCode)." }
}

function Send-Command([string]$Name, $Payload) {
    $pipe = [IO.Pipes.NamedPipeClientStream]::new('.', "${PipePrefix}_CommandPipe", 'InOut')
    try {
        $pipe.Connect(1000)
        $writer = [IO.StreamWriter]::new($pipe)
        $writer.WriteLine((@{ Command = $commands[$Name]; Payload = "$(if ($Payload) { ConvertTo-Json $Payload -Compress })" } | ConvertTo-Json -Compress))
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

function Test-Online([string]$Program, [string]$Site = $testSite) {
    & $Program --silent --output NUL --max-time 8 $Site
    $LASTEXITCODE -eq 0
}

function Wait-Online([bool]$Expected, [string]$Problem, [string]$Site = $testSite) {
    $clock = [Diagnostics.Stopwatch]::StartNew()
    while ((Test-Online $testApp $Site) -ne $Expected) {
        Assert-Running
        if ($clock.Elapsed.TotalSeconds -gt $blockLimitSeconds) { throw $Problem }
        Start-Sleep 1
    }
    # Otherwise a lost connection would look like a working block.
    if (-not (Test-Online $curl)) { throw 'This computer is offline, so blocking could not be checked.' }
}

function Test-Block {
    Copy-Item $curl $testApp
    Wait-Online $true 'The test app could not get online before it was blocked.'

    Send-Command SetApplicationBlocked @{ ExecutablePath = $testApp; Blocked = $true }
    Wait-Online $false 'A blocked app could still get online.'
    Send-Command SetApplicationBlocked @{ ExecutablePath = $testApp; Blocked = $false }
    Wait-Online $true 'An unblocked app could not get online again.'
    Write-Host 'The service blocked an app and unblocked it again.'

    $process = 0 # The LimitTargetType value
    Send-Command SetLimit @{ TargetType = $process; TargetName = 'nv-check'; DataQuotaBytes = 1000000 }
    $download = Start-Process $testApp '--silent', '--output', 'NUL', '--limit-rate', '500K', $largeFile -PassThru -WindowStyle Hidden
    try { Wait-Online $false 'An app that used up its quota could still get online.' }
    finally { if (-not $download.HasExited) { $download.Kill() } }
    Send-Command DeleteLimit @{ TargetType = $process; TargetName = 'nv-check' }
    Wait-Online $true 'An app could not get online again after its quota was deleted.'
    Write-Host 'The service blocked an app that used up its quota, and unblocked it when the quota was deleted.'
}

function Measure-Upload {
    # Timed until the site confirms the whole file. Before that, curl also counts data that Windows holds back.
    $speed = & $testApp --silent --fail --output NUL --max-time 60 --header 'Expect:' --data-binary "@$folder\upload.bin" --write-out '%{speed_upload}' $uploadSite
    if ($LASTEXITCODE -ne 0) { throw "The test upload failed with curl error $LASTEXITCODE." }
    [double]::Parse($speed, [cultureinfo]::InvariantCulture)
}

function Test-UploadLimit {
    [IO.File]::WriteAllBytes("$folder\upload.bin", [byte[]]::new($uploadLimit * 10)) # Takes 10 seconds with the limit
    $process = 0 # The LimitTargetType value
    $before = Measure-Upload
    if ($before -lt $uploadLimit * 3) { throw "This connection uploads only $before bytes/s, too slow to check a limit." }

    Send-Command SetLimit @{ TargetType = $process; TargetName = 'nv-check'; UploadLimitBytesPerSecond = $uploadLimit }
    Start-Sleep $limitChangeSeconds
    $limited = 1..3 | ForEach-Object { Measure-Upload }
    if ($limited | Where-Object { $_ -gt $uploadLimit * 1.5 -or $_ -lt $uploadLimit * 0.5 }) { throw "Uploads limited to $uploadLimit bytes/s ran at $limited bytes/s." }

    Send-Command DeleteLimit @{ TargetType = $process; TargetName = 'nv-check' }
    Start-Sleep $limitChangeSeconds
    $after = Measure-Upload
    if ($after -lt $uploadLimit * 3) { throw "Uploads still ran at only $after bytes/s after the limit was deleted." }
    Write-Host "The service limited uploads to $uploadLimit bytes/s: $before before, $limited limited, $after after."
}

function Test-SiteBlock([string]$Target, [string]$Site) {
    Wait-Online $true "$Site could not be reached before it was blocked." $Site

    Send-Command SetEndpointBlocked @{ Target = $Target; Blocked = $true }
    Wait-Online $false "$Site could still be reached after $Target was blocked." $Site
    # Nothing connects to this computer from outside, so for that direction check the rule that Windows holds.
    $addresses = foreach ($direction in 'Outbound', 'Inbound') {
        $rule = Get-NetFirewallRule -DisplayName "$siteRulePrefix$Target ($direction)"
        if ("$($rule.Direction) $($rule.Action) $($rule.Enabled)" -ne "$direction Block True") { throw "The $direction rule for $Target is wrong." }
        ($rule | Get-NetFirewallAddressFilter).RemoteAddress -join ','
    }
    if ($addresses[0] -eq 'Any' -or $addresses[0] -ne $addresses[1]) { throw "The rules for $Target cover the wrong addresses: $addresses" }

    Send-Command SetEndpointBlocked @{ Target = $Target; Blocked = $false }
    Wait-Online $true "$Site could not be reached again after $Target was unblocked." $Site
    Write-Host "The service blocked $Target in both directions, and unblocked it again."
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
        Test-Block
        Test-UploadLimit
        Test-SiteBlock $blockedDomain "https://$blockedDomain"
        Test-SiteBlock $blockedAddress "https://$blockedAddress"
    }
    else { Write-Warning 'Not running as administrator, so recording and blocking were not checked.' }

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
finally {
    if (Test-Path $testApp) {
        Get-NetFirewallRule -DisplayName 'Net-Vanguard: *' | Where-Object { $_.DisplayName.Contains($testApp) } | Remove-NetFirewallRule
    }
    if ($user -and $user.IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)) {
        foreach ($target in $blockedDomain, $blockedAddress) {
            Get-NetFirewallRule -DisplayName "$siteRulePrefix$target (*" -ErrorAction SilentlyContinue | Remove-NetFirewallRule
        }
    }
    Remove-Item $folder -Recurse -Force -ErrorAction SilentlyContinue
}
