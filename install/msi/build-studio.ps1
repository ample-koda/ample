# Builds Stairway (Ample.Stairway.exe and the files it needs) into one folder, for an installer to pack.
# Framework-dependent (it needs the .NET 9 Desktop Runtime), not a single file: the LAME dll of the MP3 export stays a separate file next to the Studio that the person can replace
# (LGPL-2.1). The folder is built without the unfinished features (no -p:Experimental).
#
#   pwsh install/msi/build-studio.ps1 -Out dist/stairway
#
# -Out must be a folder that does not exist yet or is empty. A folder with something in it is never removed: to build into a folder this script made before, pass -Replace (it is
# recognised by the file .stairway-staging that the script leaves in it); anything else is refused, so a typo or a folder with your files in it is safe. The build is made in a new
# folder next to -Out and moved into place when it is complete, so a failed build leaves nothing half made. -CheckOnly checks -Out and stops (nothing is built or changed).
param([Parameter(Mandatory)][string]$Out, [switch]$Replace, [switch]$CheckOnly)
$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest
$repo = (Resolve-Path -LiteralPath (Join-Path $PSScriptRoot '..\..')).Path
$marker = '.stairway-staging'
$target = [IO.Path]::GetFullPath($Out).TrimEnd('\', '/')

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
$work = Join-Path $parent ('.stairway-build-' + [Guid]::NewGuid().ToString('N'))
New-Item -ItemType Directory -Path $work | Out-Null
$finalTarget = $target
$target = $work
try {
$project = Join-Path $repo 'src\Ample.Stairway\Ample.Stairway.csproj'
& dotnet publish $project -c Release -r win-x64 --no-self-contained -o $target -nologo -v q
if ($LASTEXITCODE -ne 0) { throw 'the native Studio did not build' }

# what the Studio must have next to it: the program, the LAME engine of the MP3 export  and its .NET wrapper
foreach ($need in 'Ample.Stairway.exe', 'Ample.Stairway.dll', 'libmp3lame.64.dll', 'NAudio.Lame.dll') {
  if (-not (Test-Path -LiteralPath (Join-Path $target $need))) { throw "$need is missing from the Studio output '$target'." }
}

# no debug symbols or API docs in the package; the 32-bit LAME dll is never loaded by the x64 Studio
Get-ChildItem -LiteralPath $target -File -Recurse | Where-Object { $_.Extension -in '.pdb', '.xml' -or $_.Name -eq 'libmp3lame.32.dll' } | Remove-Item -Force

# a link in the output could point anywhere: the MSI takes only real files
$links = @(Get-ChildItem -LiteralPath $target -Recurse -Force | Where-Object { ($_.Attributes -band [IO.FileAttributes]::ReparsePoint) -ne 0 })
if ($links.Count -gt 0) { throw "The Studio output holds a link: $($links[0].FullName)" }

Set-Content -LiteralPath (Join-Path $target $marker) -Value 'Made by install/msi/build-studio.ps1. It may be replaced with -Replace.'
Assert-OutUsable $finalTarget   # again: what was put there during the build is not removed
if (Test-Path -LiteralPath $finalTarget) { Remove-Item -LiteralPath $finalTarget -Recurse -Force }
Move-Item -LiteralPath $target -Destination $finalTarget
$target = $finalTarget
}
catch {
  if (Test-Path -LiteralPath $work) { Remove-Item -LiteralPath $work -Recurse -Force -ErrorAction SilentlyContinue }
  throw
}

Get-ChildItem -LiteralPath $target -File -Recurse | ForEach-Object { '{0}  {1:N0} bytes' -f $_.FullName.Substring($target.Length + 1), $_.Length }
