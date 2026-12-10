# Installs the General MIDI SoundFont that AMPLE uses for gm blocks (MuseScore General, MIT licence, about 205 MB)
# into %LOCALAPPDATA%\ample\audio-packs\licensed\musescore-general (or $env:AMPLE_HOME\audio-packs\...), where the engine looks for it.
# The font is checked against the SHA-256 that AMPLE pins (src/Ample.Engine/Library/PackInstall.cs); a file that does not match is never kept.
# Run: pwsh -File install-soundfont.ps1   (Windows PowerShell 5.1 works too)
[CmdletBinding()]
param([switch]$Mirror)

$ErrorActionPreference = 'Stop'
$ProgressPreference = 'SilentlyContinue'   # the progress bar of Invoke-WebRequest makes a big download many times slower
$sha256 = 'ee51d2c4b1525e70f19a45909c4fd7a2e26d91d115fa89dbf5a6bc413d8b9bf3'
$sources = @('https://ftp.osuosl.org/pub/musescore/soundfont/MuseScore_General/', 'https://get.ample-koda.dev/mirror/musescore-general/')
if ($Mirror) { [array]::Reverse($sources) }
$assets = @('MuseScore_General.sf2', 'MuseScore_General_License.md', 'MuseScore_General_Sample_Sources.csv')

$home_ = if ($env:AMPLE_HOME) { $env:AMPLE_HOME } else { Join-Path $env:LOCALAPPDATA 'ample' }
$folder = Join-Path $home_ 'audio-packs\licensed\musescore-general'
New-Item -ItemType Directory -Force -Path $folder | Out-Null

function Get-Asset([string]$name) {
    $target = Join-Path $folder $name
    $font = $name.EndsWith('.sf2')
    if (Test-Path -LiteralPath $target) {
        if (-not $font -or (Get-FileHash -LiteralPath $target -Algorithm SHA256).Hash.ToLowerInvariant() -eq $sha256) {
            Write-Host "already there: $target"
            return
        }
        throw "$target exists but does not match the pinned SHA-256; move it away and run again."
    }

    $partial = "$target.partial"
    foreach ($base in $sources) {
        try {
            Write-Host "downloading $name from $base ..."
            Invoke-WebRequest -Uri ($base + $name) -OutFile $partial -UseBasicParsing
            if ($font) {
                $got = (Get-FileHash -LiteralPath $partial -Algorithm SHA256).Hash.ToLowerInvariant()
                if ($got -ne $sha256) { Remove-Item -LiteralPath $partial -Force; throw "the font from $base does not match the pinned SHA-256 ($got)" }
            }
            Move-Item -LiteralPath $partial -Destination $target -Force
            Write-Host "installed: $target"
            return
        }
        catch {
            Write-Warning $_.Exception.Message
            if (Test-Path -LiteralPath $partial) { Remove-Item -LiteralPath $partial -Force }
        }
    }
    throw "could not download $name"
}

foreach ($asset in $assets) { Get-Asset $asset }
Write-Host "The General MIDI SoundFont is ready: gm blocks with 'file pack:musescore-general' can play now."
