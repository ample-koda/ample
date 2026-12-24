# Builds the per-user Windows installer (MSI) of AMPLE from the win-x64 release zip.
#
#   pwsh install/msi/build-msi.ps1 -Zip dist/ample-0.1.0-win-x64.zip -Out dist/ample-0.1.0-win-x64.msi
#   (add -HubDir dist/hub for the tray hub, -StudioDir dist/studio for the native Studio and -VlcDir dist/vlc-plugin for the VLC plugin:
#   build-hub.ps1, build-studio.ps1, build-vlc.ps1)
#
# Needs the WiX 6.0.2 command line tool (the version the release workflow pins; Package.wxs uses the Files element, which WiX 4 does not know) and its UI and Util
# extensions. WiX 6 comes under the OSMF EULA (a maintenance fee is asked only above US$10,000 annual revenue from its use): read it before you use it.
#   dotnet tool install wix --version 6.0.2 --tool-path <folder>
#   <folder>\wix.exe extension add -g WixToolset.UI.wixext/6.0.2
#   <folder>\wix.exe extension add -g WixToolset.Util.wixext/6.0.2
# The extensions are asked for by name and version below: a name without a version takes the newest one in the cache of the user, which can be another major version or
# damaged. The path of wix.exe comes from -Wix or the environment variable AMPLE_WIX.
param(
  [Parameter(Mandatory)][string]$Zip,
  [Parameter(Mandatory)][string]$Out,
  [string]$Wix = $env:AMPLE_WIX,
  [string]$License = '',   # the licence text (the LICENSE file of the repository); the wizard shows it
  [string]$HubDir = '',    # the folder with Ample.Hub.exe (the tray hub) and Ample.Setup.exe (the mini wizard); without it the MSI has no hub
  [string]$StudioDir = '', # the folder of the native Studio (install/msi/build-studio.ps1); without it the MSI has no Native feature
  [string]$VlcDir = ''     # the folder of the VLC plugin (install/msi/build-vlc.ps1); without it the MSI has no VLC plugin feature
)
$ErrorActionPreference = 'Stop'
$wixVersion = '6.0.2'   # the same as the release workflow installs
if (-not $Wix) { $Wix = (Get-Command wix -ErrorAction SilentlyContinue).Source }
if (-not $Wix -or -not (Test-Path -LiteralPath $Wix)) { throw 'wix.exe was not found: pass -Wix or set AMPLE_WIX.' }
$here = Split-Path -Parent $MyInvocation.MyCommand.Path
if (-not $License) { $License = Join-Path $here '..\..\LICENSE' }
if (-not (Test-Path -LiteralPath $License)) { throw "The licence file '$License' was not found: give -License (the repository has LICENSE at its root)." }
$zipName = [IO.Path]::GetFileName($Zip)
if ($zipName -notmatch '^ample-(\d+\.\d+\.\d+)(-[0-9A-Za-z.]+)?-win-x64\.zip$') { throw "'$zipName' is not an ample-<version>-win-x64.zip." }
$version = $Matches[1]   # the MSI version is numeric (a.b.c); a pre-release suffix has no place in it

$stage = Join-Path ([IO.Path]::GetTempPath()) ('ample-msi-' + [guid]::NewGuid().ToString('N').Substring(0, 8))
try {
  New-Item -ItemType Directory -Path $stage | Out-Null
  Expand-Archive -LiteralPath $Zip -DestinationPath $stage
  $top = @(Get-ChildItem -LiteralPath $stage -Directory)
  if ($top.Count -ne 1 -or -not (Test-Path -LiteralPath (Join-Path $top[0].FullName 'ample.exe'))) { throw 'The zip does not hold one folder with ample.exe.' }
  $source = $top[0].FullName
  [IO.File]::WriteAllText((Join-Path $source 'install.json'), ('{ "how": "msi", "scope": "user", "version": "' + $version + '" }' + "`n"), (New-Object Text.UTF8Encoding $false))
  # the licence page of the wizard: the LICENSE text plus two short notes, as RTF (escaped: backslash, braces; one paragraph per line)
  function ConvertTo-Rtf([string]$text) { ($text -replace '\\', '\\\\' -replace '\{', '\{' -replace '\}', '\}') -replace "`r?`n", "\par`n" }
  $licenseText = (Get-Content -LiteralPath $License -Raw -Encoding utf8).TrimEnd()
  $rtf = '{\rtf1\ansi\deff0{\fonttbl{\f0\fswiss Segoe UI;}}\f0\fs18' + "`n" + (ConvertTo-Rtf $licenseText) + '\par\par' + "`n" +
    '{\b The General MIDI SoundFont} that this installer can fetch (MuseScore General) has its own licence (MIT) and is downloaded from its own source, checked against a fixed SHA-256.\par\par' + "`n" +
    $(if ($VlcDir) { '{\b The VLC plugin (alpha)} is a module that VLC loads; it was built against the headers of VLC (LGPL-2.1) and ships no code of VLC. VLC is not part of AMPLE.\par\par' + "`n" } else { '' }) +
    $(if ($StudioDir) { '{\b The native Studio} comes with libmp3lame.64.dll (LAME, LGPL-2.1) for the MP3 export: a separate file next to Ample.Serendipity.exe that you may replace with another build of the same library. Its licence text is LICENSES/lgpl-2.1.txt in the install folder.\par\par' + "`n" } else { '' }) +
    '{\b AMPLE is beta:} it works, and anything may still change, including the file formats, the sign-in and the server set-up.\par' + "`n}"
  [IO.File]::WriteAllText((Join-Path $stage 'license.rtf'), $rtf, (New-Object Text.ASCIIEncoding))
  $caOut = Join-Path $stage 'ca'
  & dotnet build (Join-Path $here 'CustomActions/AmpleCa.csproj') -nologo -v q -c Release -o $caOut | Out-Null
  if ($LASTEXITCODE -ne 0) { throw 'the custom action did not build' }
  $hasHub = 0
  if ($HubDir) {
    foreach ($need in 'Ample.Hub.exe', 'Ample.Setup.exe') { if (-not (Test-Path -LiteralPath (Join-Path $HubDir $need))) { throw "$need was not found in '$HubDir'." } }
    foreach ($name in 'Ample.Setup.exe', 'Ample.Setup.exe.config') { if (Test-Path -LiteralPath (Join-Path $HubDir $name)) { Copy-Item -LiteralPath (Join-Path $HubDir $name) -Destination $source } }
    $hubTarget = Join-Path $source 'hub'
    New-Item -ItemType Directory -Path $hubTarget | Out-Null
    Get-ChildItem -LiteralPath $HubDir -File | Where-Object { $_.Name -notlike 'Ample.Setup.exe*' -and $_.Extension -notin '.pdb', '.xml' } | Copy-Item -Destination $hubTarget
    $hasHub = 1
  }
  # the native Studio goes into the same install folder as the ample command (it reads spec/ and docs/ there, Z130): its files are staged apart,
  # so they belong to the Native feature only. A file that the program has too must be the same file (Core installs it); a different file with
  # the same name would be overwritten by whichever feature comes last, so it is refused.
  $hasNative = 0
  $studioSource = Join-Path $stage 'studio'
  if ($StudioDir) {
    foreach ($need in 'Ample.Serendipity.exe', 'libmp3lame.64.dll', 'NAudio.Lame.dll') {
      if (-not (Test-Path -LiteralPath (Join-Path $StudioDir $need))) { throw "$need was not found in '$StudioDir' (build it with install/msi/build-studio.ps1)." }
    }
    $studioRoot = (Resolve-Path -LiteralPath $StudioDir).Path.TrimEnd('\', '/')
    New-Item -ItemType Directory -Path $studioSource | Out-Null
    foreach ($file in Get-ChildItem -LiteralPath $studioRoot -File -Recurse -Force) {
      if (($file.Attributes -band [IO.FileAttributes]::ReparsePoint) -ne 0) { throw "Refusing a link in the Studio folder: $($file.FullName)" }
      $relative = $file.FullName.Substring($studioRoot.Length + 1)
      $inCore = Join-Path $source $relative
      if (Test-Path -LiteralPath $inCore) {
        if ((Get-FileHash -LiteralPath $inCore).Hash -eq (Get-FileHash -LiteralPath $file.FullName).Hash) { continue }
        throw "The Studio has a file '$relative' that the program has too, with other content: one of the two would overwrite the other."
      }
      $to = Join-Path $studioSource $relative
      New-Item -ItemType Directory -Path (Split-Path -Parent $to) -Force | Out-Null
      Copy-Item -LiteralPath $file.FullName -Destination $to
    }
    $hasNative = 1
  }
  # the VLC plugin: its own feature, its own folder (vlc-plugin); a link in it is refused, the host and the 64-bit VLC 3 build must be there
  $hasVlc = 0
  $vlcSource = Join-Path $stage 'vlc'
  if ($VlcDir) {
    foreach ($need in 'ample\ample-vlc-host.exe', 'plugins\vlc3-x64\libamplet_plugin.dll') {
      if (-not (Test-Path -LiteralPath (Join-Path $VlcDir $need))) { throw "$need was not found in '$VlcDir' (build it with install/msi/build-vlc.ps1)." }
    }
    $vlcRoot = (Resolve-Path -LiteralPath $VlcDir).Path.TrimEnd('\', '/')
    foreach ($file in Get-ChildItem -LiteralPath $vlcRoot -File -Recurse -Force) {
      if (($file.Attributes -band [IO.FileAttributes]::ReparsePoint) -ne 0) { throw "Refusing a link in the VLC plugin folder: $($file.FullName)" }
      $to = Join-Path $vlcSource $file.FullName.Substring($vlcRoot.Length + 1)
      New-Item -ItemType Directory -Path (Split-Path -Parent $to) -Force | Out-Null
      Copy-Item -LiteralPath $file.FullName -Destination $to
    }
    $hasVlc = 1
  }
  # the wizard with the checksums of what its elevated copy puts into Program Files: they are known only now, so it is built here once more
  if ($hasHub -and $hasVlc) {
    . (Join-Path $here 'ElevatedFiles.ps1')
    $list = Join-Path $stage 'elevated-files.txt'
    [IO.File]::WriteAllText($list, ((Get-ElevatedFileList $source $vlcSource) -join "`n") + "`n", (New-Object Text.UTF8Encoding $false))
    $setupOut = Join-Path $stage 'setup'
    & dotnet publish (Join-Path $here '../../src/Ample.Setup/Ample.Setup.csproj') -c Release -o $setupOut -nologo -v q "-p:ElevatedFiles=$list" | Out-Null
    if ($LASTEXITCODE -ne 0) { throw 'the setup wizard did not build with its list of files' }
    foreach ($name in 'Ample.Setup.exe', 'Ample.Setup.exe.config') {
      if (Test-Path -LiteralPath (Join-Path $setupOut $name)) { Copy-Item -LiteralPath (Join-Path $setupOut $name) -Destination $source -Force }
    }
  }
  $outFull = [IO.Path]::GetFullPath($Out)
  & $Wix build (Join-Path $here 'Package.wxs') (Join-Path $here 'AmpleUI.wxs') -arch x64 -ext "WixToolset.UI.wixext/$wixVersion" -ext "WixToolset.Util.wixext/$wixVersion" `
    -d "Version=$version" -d "HasHub=$hasHub" -d "HasNative=$hasNative" -d "StudioDir=$studioSource" -d "HasVlc=$hasVlc" -d "VlcDir=$vlcSource" -d "SourceDir=$source" -d "CaDll=$(Join-Path $caOut 'AmpleCa.CA.dll')" -loc (Join-Path $here 'en-us.wxl') -bindpath $here -bindpath $stage -o $outFull   # (ICE validation is a separate step: wix msi validate)
  if ($LASTEXITCODE -ne 0) { throw "wix build failed ($LASTEXITCODE)" }
  $item = Get-Item -LiteralPath $outFull
  "built $($item.FullName) ($([math]::Round($item.Length / 1MB, 1)) MB, version $version)"
}
finally { Remove-Item -LiteralPath $stage -Recurse -Force -ErrorAction SilentlyContinue }
