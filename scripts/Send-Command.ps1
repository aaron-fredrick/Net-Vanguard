# Shared by the check scripts: sends a command to the running service, and throws when it refuses.
$commands = @{ SetLimit = 4; GetLimits = 5; DeleteLimit = 6; Shutdown = 7; SetApplicationBlocked = 8; SetEndpointBlocked = 10 } # The CommandType values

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
