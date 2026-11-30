# Builds Stairway (Ample.Stairway.exe and the files it needs) into one folder, for an installer to pack.
# Framework-dependent (it needs the .NET 9 Desktop Runtime), not a single file: the LAME dll of the MP3 export stays a separate file next to the Studio that the person can replace
# (LGPL-2.1). The folder is built without the unfinished features (no -p:Experimental).
#
#   pwsh install/msi/build-studio.ps1 -Out dist/stairway
param([Parameter(Mandatory)][string]$Out)
$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest
$repo = (Resolve-Path -LiteralPath (Join-Path $PSScriptRoot '..\..')).Path
$target = [IO.Path]::GetFullPath($Out)
Remove-Item -LiteralPath $target -Recurse -Force -ErrorAction SilentlyContinue
New-Item -ItemType Directory -Path $target | Out-Null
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

Get-ChildItem -LiteralPath $target -File -Recurse | ForEach-Object { '{0}  {1:N0} bytes' -f $_.FullName.Substring($target.Length + 1), $_.Length }
