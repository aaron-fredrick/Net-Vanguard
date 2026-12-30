<#
.SYNOPSIS
Builds the zip file that a release offers for download, and its SHA-256 checksum.
#>
param(
    [Parameter(Mandatory)][ValidateSet('x64', 'x86', 'arm64')][string]$Architecture,
    [Parameter(Mandatory)][ValidatePattern('^\d+\.\d+\.\d+(-[0-9A-Za-z.-]+)?$')][string]$Version
)

$ErrorActionPreference = 'Stop'
$repository = Split-Path $PSScriptRoot
$output = Join-Path $repository 'publish'
$name = "Net-Vanguard-$Version-win-$Architecture"
$folder = Join-Path $output $name
$zip = "$folder.zip"

if (Test-Path $folder) { Remove-Item $folder -Recurse }

function Publish-Project([string]$Project, [string]$Destination, [string[]]$Options) {
    dotnet publish (Join-Path $repository $Project) -c Release -r "win-$Architecture" --self-contained true `
        -o (Join-Path $folder $Destination) "-p:Version=$Version" -p:DebugType=none @Options
    if ($LASTEXITCODE -ne 0) { throw "Publishing $Project failed." }
}

# The app looks for the service in the "daemon" folder next to its own.
Publish-Project 'NetVanguard.Daemon' 'daemon' @()
# Trimming would remove code that is only reached through JSON serialization and data binding.
Publish-Project 'NetVanguard.App' 'app' @("-p:Platform=$Architecture", '-p:PublishTrimmed=false', '-p:PublishReadyToRun=false')

foreach ($file in 'app\NetVanguard.App.exe', 'daemon\NetVanguard.Daemon.exe') {
    if (-not (Test-Path (Join-Path $folder $file))) { throw "$file is missing from the published files." }
}
Copy-Item (Join-Path $repository 'LICENSE.md'), (Join-Path $repository 'README.md'), (Join-Path $repository 'THIRD-PARTY-NOTICES.md') $folder

Compress-Archive $folder $zip -Force
$hash = (Get-FileHash $zip -Algorithm SHA256).Hash.ToLowerInvariant()
# Unix line ending, because sha256sum reads a carriage return as part of the file name.
Set-Content "$zip.sha256" "$hash  $name.zip`n" -NoNewline
Write-Host "Created $zip"
