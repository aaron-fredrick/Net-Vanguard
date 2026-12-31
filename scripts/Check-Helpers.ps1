# Shared by the check scripts.
$commands = @{ SetLimit = 4; GetLimits = 5; DeleteLimit = 6; Shutdown = 7; SetApplicationBlocked = 8; SetEndpointBlocked = 10 } # The CommandType values

$appStartLimitSeconds = 60

function Assert([bool]$Condition, [string]$Problem) { if (-not $Condition) { throw $Problem } }

# Throws when the service refuses the command.
function Send-Command([string]$Name, $Payload) {
    $prefix = if ($PipePrefix) { $PipePrefix } else { 'NetVanguard' }
    $pipe = [IO.Pipes.NamedPipeClientStream]::new('.', "${prefix}_CommandPipe", 'InOut')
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

# Opens the app and waits until its service answers.
function Open-App([string]$Path) {
    $process = Start-Process $Path -PassThru
    $clock = [Diagnostics.Stopwatch]::StartNew()
    while ($true) {
        if ($process.HasExited) { throw "The app closed by itself with exit code $($process.ExitCode)." }
        try { Send-Command GetLimits; break }
        catch [TimeoutException] { if ($clock.Elapsed.TotalSeconds -gt $appStartLimitSeconds) { throw 'The app did not start its service.' } }
    }
    $process.Refresh()
    Assert ($process.MainWindowHandle -ne 0) 'The app opened no window.'
    $process
}

function Get-OwnRules { @(Get-NetFirewallRule -DisplayName 'Net-Vanguard: *' -ErrorAction SilentlyContinue) }
