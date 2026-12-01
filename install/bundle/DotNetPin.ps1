# The one place that knows where the .NET Desktop Runtime installer comes from (dot-sourced by pin-dotnet.ps1 and build-bundle.ps1).
# The address is built from ONE fixed template on Microsoft's own download host and a checked version; nothing else (a file, an argument, the
# release metadata) can give another address. The pin (dotnet-runtime.json) holds the version, the SHA-512 and the size of that exact file.

$script:DotNetDownloadHost = 'https://builds.dotnet.microsoft.com'
$script:DotNetMetadataUrl = 'https://builds.dotnet.microsoft.com/dotnet/release-metadata/9.0/releases.json'

# the Studio and the hub are built for net9.0-windows: only a 9.0.x patch can be pinned
function Assert-DotNetVersion([string] $Version) {
  if ($Version -notmatch '^9\.0\.\d{1,3}\z') { throw "'$Version' is not a .NET 9.0 patch version (9.0.N)." }
}

function Get-DotNetRuntimeUrl([string] $Version) {
  Assert-DotNetVersion $Version
  return "$script:DotNetDownloadHost/dotnet/WindowsDesktop/$Version/windowsdesktop-runtime-$Version-win-x64.exe"
}

# reads and checks the pin; the address comes from the template, never from the file
function Read-DotNetPin([string] $Path) {
  $pin = Get-Content -LiteralPath $Path -Raw -Encoding utf8 | ConvertFrom-Json
  if (-not $pin.version) { throw "The .NET runtime is not pinned yet in '$Path': run install/bundle/pin-dotnet.ps1 -Version 9.0.N first." }
  Assert-DotNetVersion ([string] $pin.version)
  if ([string] $pin.sha512 -notmatch '^[0-9A-Fa-f]{128}\z') { throw "The pinned SHA-512 in '$Path' is not 128 hex digits." }
  $size = [long] $pin.size
  if ($size -lt 10MB -or $size -gt 500MB) { throw "The pinned size $size in '$Path' is not a plausible size of the runtime installer." }
  return [pscustomobject]@{
    Version = [string] $pin.version
    Sha512 = ([string] $pin.sha512).ToUpperInvariant()
    Size = $size
    Url = Get-DotNetRuntimeUrl ([string] $pin.version)
  }
}

# a file signed by Microsoft: the signature is valid and the signer's organisation is Microsoft Corporation
function Test-MicrosoftSignature([string] $File) {
  $signature = Get-AuthenticodeSignature -LiteralPath $File
  if ($signature.Status -ne 'Valid') { return $false }
  return $signature.SignerCertificate.Subject -match '(^|,\s*)O=Microsoft Corporation(\s*,|\z)'
}
