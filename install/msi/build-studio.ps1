#Requires -Version 7.0
# Builds Serendipity (Ample.Serendipity.exe and the files it needs) into one folder, for an installer to pack.
# Framework-dependent (it needs the .NET 9 Desktop Runtime), not a single file: the LAME dll of the MP3 export stays a separate file next to the Studio that the person can replace
# (LGPL-2.1). The folder is built without the unfinished features (no -p:Experimental).
#
#   pwsh install/msi/build-studio.ps1 -Out dist/serendipity
#
# -Out must be a folder that does not exist yet or is empty. A folder with something in it is never removed: to build into a folder this script made before, pass -Replace (it is
# recognised by the file .stairway-staging that the script leaves in it); anything else is refused, so a typo or a folder with your files in it is safe. The build is made in a new
# folder next to -Out and moved into place when it is complete, so a failed build leaves nothing half made. -CheckOnly checks -Out and stops (nothing is built or changed).
# PowerShell 7 is required: in Windows PowerShell 5.1, Remove-Item -Recurse -Force can walk through a junction in the folder and delete what it points to. -Out is also refused when
# any link (junction or symbolic link) is found anywhere under it. A relative -Out is taken from the PowerShell location (Set-Location), not from the folder of the process.
# Replacing is done by renaming the old folder aside, moving the new build in and only then removing the old one, so a step that fails (a file in use) leaves the old folder complete.
param([Parameter(Mandatory)][string]$Out, [switch]$Replace, [switch]$CheckOnly)
$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest
$repo = (Resolve-Path -LiteralPath (Join-Path $PSScriptRoot '..\..')).Path
$marker = '.stairway-staging'
if ((Get-Location).Provider.Name -ne 'FileSystem') { throw 'Run this script from a file system location. Nothing was changed.' }
$target = [IO.Path]::GetFullPath([IO.Path]::Combine((Get-Location).ProviderPath, $Out)).TrimEnd('\', '/')

function Test-SameOrInside([string]$path, [string]$folder) {
  $p = $path.TrimEnd('\', '/'); $f = $folder.TrimEnd('\', '/')
  return $p.Equals($f, [StringComparison]::OrdinalIgnoreCase) -or $p.StartsWith($f + '\', [StringComparison]::OrdinalIgnoreCase)
}

# folders that are never an output folder: a drive root, this repository and every folder around it, the profile of the person, the system folders
$never = @([IO.Path]::GetPathRoot($target), $env:USERPROFILE, $env:SystemRoot, $env:ProgramFiles, [Environment]::GetEnvironmentVariable('ProgramFiles(x86)'), $env:ProgramData, $env:LOCALAPPDATA, $env:APPDATA) | Where-Object { $_ }
foreach ($folder in $never) {
  if ($target.Equals($folder.TrimEnd('\', '/'), [StringComparison]::OrdinalIgnoreCase)) { throw "'$target' is not an output folder (it is a drive, profile or system folder). Nothing was changed." }
}
if (Test-SameOrInside $repo $target) { throw "'$target' is this repository or a folder around it. Nothing was changed." }
# the checks of -Out: made now, and made again just before anything is removed (the build takes minutes, and a file can be put into the folder meanwhile)
function Assert-OutUsable([string]$folder) {
  if (Test-Path -LiteralPath $folder) {
    $item = Get-Item -LiteralPath $folder -Force
    if (-not $item.PSIsContainer) { throw "'$folder' is a file. Nothing was changed." }
    if (($item.Attributes -band [IO.FileAttributes]::ReparsePoint) -ne 0) { throw "'$folder' is a link. Nothing was changed." }
    # a link anywhere below is refused too: a removal of the folder must never reach what the link points to
    $links = @(Get-ChildItem -LiteralPath $folder -Recurse -Force -ErrorAction Stop | Where-Object { ($_.Attributes -band [IO.FileAttributes]::ReparsePoint) -ne 0 })
    if ($links.Count -gt 0) { throw "'$folder' holds a link (junction or symbolic link): $($links[0].FullName). Nothing was changed." }
    $inside = @(Get-ChildItem -LiteralPath $folder -Force)
    if ($inside.Count -gt 0) {
      if (-not $Replace) { throw "'$folder' is not empty. Choose a new or empty folder (or pass -Replace for a folder this script made). Nothing was changed." }
      if (-not (Test-Path -LiteralPath (Join-Path $folder $marker))) { throw "'$folder' is not empty and was not made by this script (no $marker in it), so it is not replaced. Nothing was changed." }
    }
  }
}
Assert-OutUsable $target
if ($CheckOnly) { Write-Output "ok: '$target' can be used"; return }

# the build is made next to the target and moved into place when it is complete
$parent = Split-Path -Parent $target
New-Item -ItemType Directory -Path $parent -Force | Out-Null
$work = Join-Path $parent ('.serendipity-build-' + [Guid]::NewGuid().ToString('N'))
New-Item -ItemType Directory -Path $work | Out-Null
$finalTarget = $target
$target = $work
$keepWork = $false
try {
$project = Join-Path $repo 'src\Ample.Serendipity\Ample.Serendipity.csproj'
& dotnet publish $project -c Release -r win-x64 --no-self-contained -o $target -nologo -v q
if ($LASTEXITCODE -ne 0) { throw 'the native Studio did not build' }

# what the Studio must have next to it: the program, the LAME engine of the MP3 export  and its .NET wrapper
foreach ($need in 'Ample.Serendipity.exe', 'Ample.Serendipity.dll', 'libmp3lame.64.dll', 'NAudio.Lame.dll') {
  if (-not (Test-Path -LiteralPath (Join-Path $target $need))) { throw "$need is missing from the Studio output '$target'." }
}

# the plugin glue (CLAP/VST hosts, self-contained x64 and x86) goes in plugin-glue\x64 and plugin-glue\x86 next to the Studio: ForeignPlugins looks there first (AppContext.BaseDirectory)
& (Join-Path $repo 'tools\build-plugin-glue.ps1') -Out (Join-Path $target 'plugin-glue')
foreach ($need in 'plugin-glue\x64\ample-plugin-glue.exe', 'plugin-glue\x86\ample-plugin-glue.exe') {
  if (-not (Test-Path -LiteralPath (Join-Path $target $need))) { throw "$need is missing from the Studio output '$target'." }
}

# no debug symbols or API docs in the package; the 32-bit LAME dll is never loaded by the x64 Studio
Get-ChildItem -LiteralPath $target -File -Recurse | Where-Object { $_.Extension -in '.pdb', '.xml' -or $_.Name -eq 'libmp3lame.32.dll' } | Remove-Item -Force

# spec/ is in the publish output (the project copies it), but the core of the MSI installs spec/ in the same folder: the Studio's copy would be a second file for each path
$studioSpec = Join-Path $target 'spec'
if (Test-Path -LiteralPath $studioSpec) { Remove-Item -LiteralPath $studioSpec -Recurse -Force }

# a link in the output could point anywhere: the MSI takes only real files
$links = @(Get-ChildItem -LiteralPath $target -Recurse -Force | Where-Object { ($_.Attributes -band [IO.FileAttributes]::ReparsePoint) -ne 0 })
if ($links.Count -gt 0) { throw "The Studio output holds a link: $($links[0].FullName)" }

Set-Content -LiteralPath (Join-Path $target $marker) -Value 'Made by install/msi/build-studio.ps1. It may be replaced with -Replace.'
Assert-OutUsable $finalTarget   # again: what was put there during the build is not removed
# the old folder is renamed aside first, with one rename (Directory.Move; Move-Item can fall back to moving file by file) that fails at once, and changes nothing, when a file in it is in use; then the new build is moved in, and only then the old one is removed
$aside = $null
if (Test-Path -LiteralPath $finalTarget) {
  $aside = Join-Path $parent ('.serendipity-old-' + [Guid]::NewGuid().ToString('N'))
  [IO.Directory]::Move($finalTarget, $aside)
}
try { [IO.Directory]::Move($target, $finalTarget) }
catch {
  if ($aside) {
    try { [IO.Directory]::Move($aside, $finalTarget) }
    catch { $keepWork = $true; throw "The new build could not be moved into place and the old folder could not be put back. The old folder is '$aside' and the new build is '$work'. Nothing was removed. $($_.Exception.Message)" }
  }
  throw
}
$target = $finalTarget
if ($aside) { Remove-Item -LiteralPath $aside -Recurse -Force -ErrorAction SilentlyContinue; if (Test-Path -LiteralPath $aside) { Write-Warning "The old folder '$aside' could not be removed completely; remove it yourself." } }
}
catch {
  if (-not $keepWork -and (Test-Path -LiteralPath $work)) { Remove-Item -LiteralPath $work -Recurse -Force -ErrorAction SilentlyContinue }
  throw
}

Get-ChildItem -LiteralPath $target -File -Recurse | ForEach-Object { '{0}  {1:N0} bytes' -f $_.FullName.Substring($target.Length + 1), $_.Length }
