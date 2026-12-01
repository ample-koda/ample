# Pins the .NET 9 Desktop Runtime (x64) installer that the AMPLE setup program may download: writes its version, SHA-512 and size into
# dotnet-runtime.json, after three checks of the downloaded file:
#   1. the address in Microsoft's release metadata is exactly the fixed template of DotNetPin.ps1 (no other address is ever used);
#   2. the SHA-512 of the file is the one Microsoft publishes in that metadata;
#   3. the file carries a valid Authenticode signature of Microsoft Corporation.
# Run it by hand when a new .NET 9 patch should be pinned, and commit the changed json (the diff shows the new version and hash).
#
#   pwsh install/bundle/pin-dotnet.ps1 -Version 9.0.11
param([Parameter(Mandatory)][string] $Version)
$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest
. (Join-Path $PSScriptRoot 'DotNetPin.ps1')
Assert-DotNetVersion $Version
$url = Get-DotNetRuntimeUrl $Version

$metadata = Invoke-RestMethod -Uri $script:DotNetMetadataUrl
$releases = @($metadata.releases | Where-Object { $_.PSObject.Properties['windowsdesktop'] -and $_.windowsdesktop.version -eq $Version })
if ($releases.Count -ne 1) { throw "Microsoft's release metadata has $($releases.Count) releases with the Windows Desktop Runtime $Version (expected one)." }
$files = @($releases[0].windowsdesktop.files | Where-Object { $_.rid -eq 'win-x64' -and $_.url -like '*.exe' })
if ($files.Count -ne 1) { throw "The metadata of $Version has $($files.Count) win-x64 installers (expected one)." }
if ($files[0].url -ne $url) { throw "The metadata gives the address '$($files[0].url)', not the fixed '$url': refused." }
$published = [string] $files[0].hash
if ($published -notmatch '^[0-9A-Fa-f]{128}\z') { throw "The published hash of $Version is not a SHA-512." }

$folder = Join-Path ([IO.Path]::GetTempPath()) ('ample-dotnet-pin-' + [guid]::NewGuid().ToString('N').Substring(0, 8))
New-Item -ItemType Directory -Path $folder | Out-Null
try {
  $file = Join-Path $folder "windowsdesktop-runtime-$Version-win-x64.exe"
  Invoke-WebRequest -Uri $url -OutFile $file
  $hash = (Get-FileHash -LiteralPath $file -Algorithm SHA512).Hash
  if ($hash -ne $published.ToUpperInvariant()) { throw "The downloaded file has the SHA-512 $hash, not the published $published." }
  if (-not (Test-MicrosoftSignature $file)) { throw 'The downloaded file has no valid Authenticode signature of Microsoft Corporation.' }
  $size = (Get-Item -LiteralPath $file).Length
  $pin = [ordered]@{
    note = 'Pinned by install/bundle/pin-dotnet.ps1 only (it checks Microsoft''s release metadata and the Authenticode signature).'
    version = $Version
    sha512 = $hash
    size = $size
    pinned = (Get-Date).ToString('yyyy-MM-dd', [Globalization.CultureInfo]::InvariantCulture)
  }
  $json = ($pin | ConvertTo-Json) + "`n"
  [IO.File]::WriteAllText((Join-Path $PSScriptRoot 'dotnet-runtime.json'), $json, (New-Object Text.UTF8Encoding $false))
  $check = Read-DotNetPin (Join-Path $PSScriptRoot 'dotnet-runtime.json')
  "pinned the Windows Desktop Runtime $($check.Version) ($($check.Size) bytes) from $($check.Url)"
}
finally { Remove-Item -LiteralPath $folder -Recurse -Force -ErrorAction SilentlyContinue }
