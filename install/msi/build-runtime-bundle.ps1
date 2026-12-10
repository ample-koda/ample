#Requires -Version 7.0
# Makes the .NET runtime bundle: a "dotnet root" folder with the two runtimes that the Windows studio (Serendipity) and the tray hub need (Microsoft.NETCore.App and
# Microsoft.WindowsDesktop.App, win-x64) and the host that finds them. It is meant to sit as the folder "runtime" next to the programs: they look there first
# (AppHostRelativeDotNet in Ample.Serendipity.csproj and Ample.Hub.csproj) and then in the runtime that is installed on the computer. The Tune-up offers it to a person
# who has no .NET 9 Desktop Runtime and no administrator permission to install one.
#
#   pwsh install/msi/build-runtime-bundle.ps1 -Out dist/runtime -Version 9.0.19      (downloads the runtimes with Microsoft's dotnet-install script)
#   pwsh install/msi/build-runtime-bundle.ps1 -Out dist/runtime -From "$env:ProgramFiles\dotnet"   (takes the newest 9.x of the two runtimes of an installed .NET)
#
# -Out must not exist or be empty (and not be a link): nothing in it is ever removed. A relative -Out is taken from the PowerShell location (Set-Location), not from the folder of the
# process. PowerShell 7 is required (as for build-studio.ps1). -CheckOnly checks -Out and stops. The folder gets a bundle.json that says which versions it holds.
param(
  [Parameter(Mandatory)][string]$Out,
  [string]$Version = '',
  [string]$From = '',
  [switch]$CheckOnly
)
$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest
if ((Get-Location).Provider.Name -ne 'FileSystem') { throw 'Run this script from a file system location. Nothing was changed.' }
$target = [IO.Path]::GetFullPath([IO.Path]::Combine((Get-Location).ProviderPath, $Out)).TrimEnd('\', '/')
if (Test-Path -LiteralPath $target) {
  $item = Get-Item -LiteralPath $target -Force
  if (-not $item.PSIsContainer) { throw "'$target' is a file. Nothing was changed." }
  if (($item.Attributes -band [IO.FileAttributes]::ReparsePoint) -ne 0) { throw "'$target' is a link. Nothing was changed." }
  if (@(Get-ChildItem -LiteralPath $target -Force).Count -gt 0) { throw "'$target' is not empty. Choose a new or empty folder. Nothing was changed." }
}
if ($CheckOnly) { Write-Output "ok: '$target' can be used"; return }
if (-not $From -and -not $Version) { throw 'Give -Version (to download the runtimes) or -From (an installed dotnet folder).' }

function Newest([string]$folder) {
  # the newest 9.x folder of the installed runtimes (the apps are built for net9.0)
  $found = @(Get-ChildItem -LiteralPath $folder -Directory -ErrorAction Stop | Where-Object { $_.Name -match '^9\.\d+\.\d+$' } | Sort-Object { [version]$_.Name })
  if ($found.Count -eq 0) { throw "No 9.x runtime in '$folder'." }
  return $found[-1].Name
}

New-Item -ItemType Directory -Path $target -Force | Out-Null
try {
  if ($From) {
    $root = [IO.Path]::GetFullPath([IO.Path]::Combine((Get-Location).ProviderPath, $From))
    $core = Newest (Join-Path $root 'shared\Microsoft.NETCore.App')
    $desktop = Newest (Join-Path $root 'shared\Microsoft.WindowsDesktop.App')
    $fxr = Newest (Join-Path $root 'host\fxr')
    foreach ($relative in "shared\Microsoft.NETCore.App\$core", "shared\Microsoft.WindowsDesktop.App\$desktop", "host\fxr\$fxr") {
      $to = Join-Path $target $relative
      New-Item -ItemType Directory -Path (Split-Path -Parent $to) -Force | Out-Null
      Copy-Item -LiteralPath (Join-Path $root $relative) -Destination $to -Recurse
    }
    foreach ($licence in 'LICENSE.txt', 'ThirdPartyNotices.txt') {
      if (Test-Path -LiteralPath (Join-Path $root $licence)) { Copy-Item -LiteralPath (Join-Path $root $licence) -Destination $target }
    }
  }
  else {
    # Microsoft's own script (it checks what it downloads); the two runtimes go into the same folder
    $script = Join-Path ([IO.Path]::GetTempPath()) ('dotnet-install-' + [guid]::NewGuid().ToString('N').Substring(0, 8) + '.ps1')
    try {
      Invoke-WebRequest -Uri 'https://dot.net/v1/dotnet-install.ps1' -OutFile $script -UseBasicParsing
      foreach ($kind in 'dotnet', 'windowsdesktop') {
        & $script -Runtime $kind -Version $Version -InstallDir $target -Architecture x64 -NoPath
        if ($LASTEXITCODE -ne 0 -and $null -ne $LASTEXITCODE) { throw "dotnet-install ($kind) failed: $LASTEXITCODE" }
      }
    }
    finally { Remove-Item -LiteralPath $script -Force -ErrorAction SilentlyContinue }
    $core = Newest (Join-Path $target 'shared\Microsoft.NETCore.App')
    $desktop = Newest (Join-Path $target 'shared\Microsoft.WindowsDesktop.App')
    $fxr = Newest (Join-Path $target 'host\fxr')
    # the muxer is not needed: the programs have their own host
    Remove-Item -LiteralPath (Join-Path $target 'dotnet.exe') -Force -ErrorAction SilentlyContinue
  }

  foreach ($need in "host\fxr\$fxr\hostfxr.dll", "shared\Microsoft.NETCore.App\$core\hostpolicy.dll", "shared\Microsoft.WindowsDesktop.App\$desktop\PresentationFramework.dll") {
    if (-not (Test-Path -LiteralPath (Join-Path $target $need))) { throw "The bundle lacks $need." }
  }
  $info = [ordered]@{ runtime = $core; windowsDesktop = $desktop; hostfxr = $fxr; platform = 'win-x64' }
  [IO.File]::WriteAllText((Join-Path $target 'bundle.json'), (($info | ConvertTo-Json) + "`n"), (New-Object Text.UTF8Encoding $false))
}
catch {
  # what was made here is removed again (the folder was new or empty)
  Get-ChildItem -LiteralPath $target -Force | Remove-Item -Recurse -Force -ErrorAction SilentlyContinue
  throw
}

$bytes = (Get-ChildItem -LiteralPath $target -Recurse -File | Measure-Object Length -Sum).Sum
"runtime bundle in '$target': Microsoft.NETCore.App $core, Microsoft.WindowsDesktop.App $desktop, hostfxr $fxr ({0:N0} MB, {1} files)" -f ($bytes / 1MB), @(Get-ChildItem -LiteralPath $target -Recurse -File).Count
