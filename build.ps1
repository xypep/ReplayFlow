<#
.SYNOPSIS
    Builds ReplayClip into dist\. Needs internet access once (NuGet and FFmpeg); the app itself never does.
.PARAMETER SelfContained
    Bundles the .NET runtime, so the target PC needs nothing installed. Adds about 110 MB.
#>
param([switch]$SelfContained)

$ErrorActionPreference = 'Stop'
$ProgressPreference = 'SilentlyContinue' # Speeds up downloads considerably in Windows PowerShell 5.1.

$ffmpegZip = 'ffmpeg-n9.1-latest-win64-gpl-9.1.zip'
$releaseUrl = 'https://github.com/BtbN/FFmpeg-Builds/releases/download/latest'
$tools = Join-Path $PSScriptRoot '.tools'
$dist = Join-Path $PSScriptRoot 'dist'
$ffmpeg = Join-Path $tools 'ffmpeg.exe'

if (-not (Test-Path $ffmpeg)) {
    Write-Host 'Downloading FFmpeg (about 200 MB, only once)...'
    New-Item -ItemType Directory -Force $tools | Out-Null
    $zip = Join-Path $tools $ffmpegZip
    $sums = Join-Path $tools 'checksums.sha256'
    Invoke-WebRequest "$releaseUrl/$ffmpegZip" -OutFile $zip -UseBasicParsing
    Invoke-WebRequest "$releaseUrl/checksums.sha256" -OutFile $sums -UseBasicParsing

    $line = Get-Content $sums | Where-Object { $_.EndsWith("  $ffmpegZip") }
    $expected = "$line".Split(' ')[0]
    $actual = (Get-FileHash $zip -Algorithm SHA256).Hash
    if (-not $expected -or $actual -ne $expected) {
        Remove-Item $zip
        throw 'FFmpeg checksum mismatch. Please run the script again.'
    }

    $extracted = Join-Path $tools 'extracted'
    Expand-Archive $zip $extracted -Force
    Get-ChildItem $extracted -Recurse -Filter 'ffmpeg.exe' | Select-Object -First 1 | Move-Item -Destination $ffmpeg
    Remove-Item $extracted -Recurse
    Remove-Item $zip, $sums
}

$mode = if ($SelfContained) { '--self-contained' } else { '--no-self-contained' }
foreach ($name in 'ReplayClip', 'ReplayClip.UI') {
    $project = Join-Path (Join-Path (Join-Path $PSScriptRoot 'src') $name) "$name.csproj"
    dotnet publish $project -c Release -r win-x64 $mode -o $dist -p:DebugType=none
    if ($LASTEXITCODE -ne 0) { throw "Building $name failed. If ReplayClip is running, exit it first." }
}

Copy-Item $ffmpeg $dist -Force
Write-Host "Done: $(Join-Path $dist 'ReplayClip.exe')"
