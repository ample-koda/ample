# Builds the AMPLE setup program (a WiX Burn bundle) around an AMPLE MSI: the bundle offers to install the pinned .NET 9 Desktop Runtime (x64)
# from Microsoft's own address (see Bundle.wxs and DotNetPin.ps1), then runs the MSI with its own wizard.
#
#   pwsh install/bundle/build-bundle.ps1 -Msi dist/ample-0.1.30-win-x64.msi -Out dist/ample-0.1.30-win-x64-setup.exe
#
# Needs wix.exe (WiX 6.0.2, as build-msi.ps1) with the extensions WixToolset.Bal.wixext, WixToolset.Netfx.wixext and WixToolset.Util.wixext
# at the same version. The path of wix.exe comes from -Wix or the environment variable AMPLE_WIX.
param(
  [Parameter(Mandatory)][string] $Msi,
  [Parameter(Mandatory)][string] $Out,
  [string] $Wix = $env:AMPLE_WIX
)
$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest
. (Join-Path $PSScriptRoot 'DotNetPin.ps1')
if (-not $Wix) { $Wix = (Get-Command wix -ErrorAction SilentlyContinue).Source }
if (-not $Wix -or -not (Test-Path -LiteralPath $Wix)) { throw 'wix.exe was not found: pass -Wix or set AMPLE_WIX.' }
$msiFull = [IO.Path]::GetFullPath($Msi)
if (-not (Test-Path -LiteralPath $msiFull)) { throw "The MSI '$msiFull' was not found." }
$msiName = [IO.Path]::GetFileName($msiFull)
if ($msiName -notmatch '^ample-(\d+\.\d+\.\d+)(-[0-9A-Za-z.]+)?-win-x64\.msi\z') { throw "'$msiName' is not an ample-<version>-win-x64.msi." }
$version = $Matches[1]
$pin = Read-DotNetPin (Join-Path $PSScriptRoot 'dotnet-runtime.json')   # throws when not pinned; the address comes from the fixed template

$msiFolder = Join-Path $PSScriptRoot '..\msi'
$outFull = [IO.Path]::GetFullPath($Out)
& $Wix build (Join-Path $PSScriptRoot 'Bundle.wxs') -arch x64 -ext WixToolset.Bal.wixext -ext WixToolset.Netfx.wixext -ext WixToolset.Util.wixext `
  -d "Version=$version" -d "MsiPath=$msiFull" -d "DotNetVersion=$($pin.Version)" -d "DotNetUrl=$($pin.Url)" -d "DotNetSha512=$($pin.Sha512)" `
  -d "DotNetSize=$($pin.Size)" -bindpath $PSScriptRoot -bindpath $msiFolder -o $outFull
if ($LASTEXITCODE -ne 0) { throw "wix build of the bundle failed ($LASTEXITCODE)" }
$item = Get-Item -LiteralPath $outFull
"built $($item.FullName) ($([math]::Round($item.Length / 1MB, 1)) MB, version $version, .NET Desktop Runtime $($pin.Version) on demand)"
