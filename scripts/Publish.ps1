<#
.SYNOPSIS
Builds the installer and the portable zip file that a release offers for download, and their SHA-256 checksums.
.DESCRIPTION
The installer needs Inno Setup 6 (https://jrsoftware.org/isinfo.php). Use -ZipOnly to do without it.
#>
param(
    [Parameter(Mandatory)][ValidateSet('x64', 'x86', 'arm64')][string]$Architecture,
    [Parameter(Mandatory)][ValidatePattern('^\d+\.\d+\.\d+(-[0-9A-Za-z.-]+)?$')][string]$Version,
    [switch]$ZipOnly
)

$ErrorActionPreference = 'Stop'
$repository = Split-Path $PSScriptRoot
$output = Join-Path $repository 'publish'
$name = "Net-Vanguard-$Version-portable-$Architecture"
$folder = Join-Path $output $name
$zip = "$folder.zip"

$innoSetup = Join-Path ${env:ProgramFiles(x86)} 'Inno Setup 6\ISCC.exe'

if (-not $ZipOnly -and -not (Test-Path $innoSetup)) { throw 'Inno Setup 6 is not installed. Install it, or use -ZipOnly.' }
if (Test-Path $folder) { Remove-Item $folder -Recurse }

function Publish-Project([string]$Project, [string]$Destination, [string[]]$Options) {
    dotnet publish (Join-Path $repository $Project) -c Release -r "win-$Architecture" --self-contained true `
        -o (Join-Path $folder $Destination) "-p:Version=$Version" -p:DebugType=none @Options
    if ($LASTEXITCODE -ne 0) { throw "Publishing $Project failed." }
}

function Write-Checksum([string]$File) {
    $hash = (Get-FileHash $File -Algorithm SHA256).Hash.ToLowerInvariant()
    # Unix line ending, because sha256sum reads a carriage return as part of the file name.
    Set-Content "$File.sha256" "$hash  $(Split-Path $File -Leaf)`n" -NoNewline
    Write-Host "Created $File"
}

# The app looks for the service in the "daemon" folder next to its own.
Publish-Project 'NetVanguard.Daemon' 'daemon' @()
# Trimming would remove code that is only reached through JSON serialization and data binding.
Publish-Project 'NetVanguard.App' 'app' @("-p:Platform=$Architecture", '-p:PublishTrimmed=false', '-p:PublishReadyToRun=false')

foreach ($file in 'app\NetVanguard.App.exe', 'daemon\NetVanguard.Daemon.exe') {
    if (-not (Test-Path (Join-Path $folder $file))) { throw "$file is missing from the published files." }
}
Copy-Item (Join-Path $repository 'LICENSE.md'), (Join-Path $repository 'README.md'), (Join-Path $repository 'THIRD-PARTY-NOTICES.md') $folder

# DataFolder.cs looks for this file. The installer leaves it out.
Set-Content (Join-Path $folder 'portable.txt') 'This file makes Net-Vanguard save its history, limits, settings and logs in this folder. Keep it here.'

Compress-Archive $folder $zip -Force
Write-Checksum $zip

if (-not $ZipOnly) {
    $installer = "Net-Vanguard-$Version-setup-$Architecture"
    $windows = @{ x64 = 'x64os'; x86 = 'x86os'; arm64 = 'arm64' }[$Architecture] # Inno Setup's names
    & $innoSetup /Qp "/DVersion=$Version" "/DNumericVersion=$($Version.Split('-')[0])" "/DWindows=$windows" `
        "/DSource=$folder" "/O$output" "/F$installer" (Join-Path $repository 'installer\Net-Vanguard.iss')
    if ($LASTEXITCODE -ne 0) { throw 'Building the installer failed.' }
    Write-Checksum (Join-Path $output "$installer.exe")
}
