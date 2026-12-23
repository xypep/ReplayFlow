<#
.SYNOPSIS
    Builds Replayflow into dist\. Needs internet access for NuGet packages and, unless a suitable FFmpeg is
    already installed, for FFmpeg.
.PARAMETER SelfContained
    Bundles the .NET runtime, so the target PC needs nothing installed. Adds about 110 MB.
.PARAMETER Package
    Creates the two files of a release in release\ instead, for the updater of the app. Without FFmpeg, because
    an update keeps the existing one. Raise the version in Directory.Build.props first.
#>
param([switch]$SelfContained, [switch]$Package)

$ErrorActionPreference = 'Stop'

$ffmpegZip = 'ffmpeg-n9.1-latest-win64-gpl-9.1.zip'
$releaseUrl = 'https://github.com/BtbN/FFmpeg-Builds/releases/download/latest'
$tools = Join-Path $PSScriptRoot '.tools'
$dist = Join-Path $PSScriptRoot 'dist'
$ffmpeg = Join-Path $tools 'ffmpeg.exe'

# Everything the app asks FFmpeg for. Old or reduced builds lack some of it.
$requiredFeatures = 'ddagrab', 'scale_d3d11', 'gdigrab', 'h264_nvenc', 'hevc_nvenc', 'libx264'

function Test-Ffmpeg([string]$path) {
    # Shortcuts of package managers and builds with separate DLLs are tiny and do not work on their own.
    if ((Get-Item $path).Length -lt 20MB) { return $false }
    $features = foreach ($list in '-filters', '-encoders', '-devices') { & $path -hide_banner $list }
    $missing = $requiredFeatures | Where-Object { "$features" -notmatch "\b$_\b" }
    return -not $missing
}

function Copy-InstalledFfmpeg {
    $installed = Get-Command ffmpeg -CommandType Application -ErrorAction SilentlyContinue | Select-Object -First 1
    if (-not $installed) { return $false }

    Copy-Item $installed.Source $ffmpeg # Tests the copy, because that is what ends up next to the app.
    if (Test-Ffmpeg $ffmpeg) {
        Write-Host "Using the installed FFmpeg: $($installed.Source)"
        return $true
    }
    Remove-Item $ffmpeg
    Write-Host "The installed FFmpeg lacks features Replayflow needs: $($installed.Source)"
    return $false
}

function Save-File([string]$url, [string]$path) {
    # Part of Windows since 2018. Invoke-WebRequest would show no usable progress.
    $curl = Get-Command curl -CommandType Application | Select-Object -First 1
    & $curl.Source --fail --location --progress-bar --output $path $url
    if ($LASTEXITCODE -ne 0) { throw "Download failed: $url" }
}

function Install-Ffmpeg {
    Write-Host 'Downloading FFmpeg (about 200 MB, only once)...'
    $zip = Join-Path $tools $ffmpegZip
    $sums = Join-Path $tools 'checksums.sha256'
    Save-File "$releaseUrl/$ffmpegZip" $zip
    Save-File "$releaseUrl/checksums.sha256" $sums

    $line = Get-Content $sums | Where-Object { $_.EndsWith("  $ffmpegZip") }
    $expected = "$line".Split(' ')[0]
    $actual = (Get-FileHash $zip -Algorithm SHA256).Hash
    if (-not $expected -or $actual -ne $expected) {
        Remove-Item $zip
        throw 'FFmpeg checksum mismatch. Please run the script again.'
    }

    Write-Host 'Extracting FFmpeg...'
    $extracted = Join-Path $tools 'extracted'
    Expand-Archive $zip $extracted -Force
    Get-ChildItem $extracted -Recurse -Filter 'ffmpeg.exe' | Select-Object -First 1 | Move-Item -Destination $ffmpeg
    Remove-Item $extracted -Recurse
    Remove-Item $zip, $sums
}

function Publish-App([string]$folder) {
    $mode = if ($SelfContained) { '--self-contained' } else { '--no-self-contained' }
    foreach ($name in 'Replayflow', 'Replayflow.UI') {
        $project = Join-Path (Join-Path (Join-Path $PSScriptRoot 'src') $name) "$name.csproj"
        dotnet publish $project -c Release -r win-x64 $mode -o $folder -p:DebugType=none
        if ($LASTEXITCODE -ne 0) { throw "Building $name failed. If Replayflow is running, exit it first." }
    }
}

# Checked first, so that nobody waits for a download only to find out afterwards.
$sdks = if (Get-Command dotnet -ErrorAction SilentlyContinue) { dotnet --list-sdks }
if (-not ($sdks | Where-Object { [int]$_.Split('.')[0] -ge 10 })) {
    throw 'The .NET 10 SDK is missing. Install it with "winget install Microsoft.DotNet.SDK.10" and open a new terminal.'
}

if ($Package) {
    $release = Join-Path $PSScriptRoot 'release'
    if (Test-Path $release) { Remove-Item $release -Recurse }
    $files = Join-Path $release 'files'
    Publish-App $files

    $version = ([xml](Get-Content (Join-Path $PSScriptRoot 'Directory.Build.props'))).Project.PropertyGroup.Version
    foreach ($name in 'Replayflow.dll', 'Replayflow.UI.dll') {
        $built = [Reflection.AssemblyName]::GetAssemblyName((Join-Path $files $name)).Version.ToString(3)
        if ($built -ne $version) { throw "$name has version $built instead of $version." }
    }

    $zip = Join-Path $release 'Replayflow.zip'
    Compress-Archive (Join-Path $files '*') $zip
    Remove-Item $files -Recurse
    $hash = (Get-FileHash $zip -Algorithm SHA256).Hash.ToLower()
    Set-Content "$zip.sha256" "$hash  Replayflow.zip" -Encoding Ascii

    Write-Host "Done: create a release with the tag v$version and attach both files from $release"
    return
}

# Windows locks the files of a running program, which would end in dozens of error messages.
if (Get-Process 'Replayflow*' -ErrorAction SilentlyContinue | Where-Object { $_.Path -and $_.Path.StartsWith($dist, 'OrdinalIgnoreCase') }) {
    throw 'Replayflow is still running. Right-click its icon next to the clock, choose Exit and run the script again.'
}

if (-not (Test-Path $ffmpeg)) {
    New-Item -ItemType Directory -Force $tools | Out-Null
    if (-not (Copy-InstalledFfmpeg)) { Install-Ffmpeg }
}

# Older versions built into the source folders. Those programs look finished, but do not work.
Get-ChildItem (Join-Path $PSScriptRoot 'src'), (Join-Path $PSScriptRoot 'tests') -Directory |
    ForEach-Object { Join-Path $_.FullName 'bin'; Join-Path $_.FullName 'obj' } |
    Where-Object { Test-Path $_ } |
    Remove-Item -Recurse -Force

Publish-App $dist

# The app used to be called ReplayClip. Its old programs would otherwise stay next to the new ones.
Get-ChildItem $dist -Filter 'ReplayClip*' | Remove-Item

Copy-Item $ffmpeg $dist -Force
Write-Host "Done: $(Join-Path $dist 'Replayflow.exe')"
Write-Host 'Start it with "Start Replayflow.cmd".'
