#Requires -Version 7.0
# Builds the folder of the VLC plugin (alpha) for the MSI (build-msi.ps1 -VlcDir) and for the system-wide copy of the Tune-up:
#
#   <Out>\ample\ample-vlc-host.exe                     the host (self-contained, one file; spec/ and docs/ come from the AMPLE install folder two up)
#   <Out>\plugins\vlc3-x64\libamplet_plugin.dll       VLC 3, 64-bit
#   <Out>\plugins\vlc3-x86\libamplet_plugin.dll       VLC 3, 32-bit
#   <Out>\plugins\vlc4-x64\libamplet_plugin.dll       VLC 4, 64-bit
#
#   pwsh install/msi/build-vlc.ps1 -Out dist/vlc-plugin -Vlc3 <unpacked VLC 3 win64> [-Vlc3x86 <unpacked VLC 3 win32>] [-Vlc4 <unpacked VLC 4 win64>]
#
# Each VLC folder is the unpacked .7z of VideoLAN (it holds sdk\include\vlc\plugins and sdk\lib); a target whose folder is not given is left out, the 64-bit VLC 3
# build is required. The 32-bit SDK ships a MinGW import library that the MSVC linker refuses (SAFESEH), so an import library is made from the exports of its
# libvlccore.dll. Needs Visual Studio (C tools and CMake) and the .NET 9 SDK. -Out must not exist yet or be empty. The plugin version is the AMPLE version of
# Directory.Build.props (or -Version).
param(
  [Parameter(Mandatory)][string]$Out,
  [Parameter(Mandatory)][string]$Vlc3,
  [string]$Vlc3x86 = '',
  [string]$Vlc4 = '',
  [string]$Version = ''
)
$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest
$repo = (Resolve-Path -LiteralPath (Join-Path $PSScriptRoot '..\..')).Path
$target = [IO.Path]::GetFullPath([IO.Path]::Combine((Get-Location).ProviderPath, $Out))
if ((Test-Path -LiteralPath $target) -and @(Get-ChildItem -LiteralPath $target -Force).Count -gt 0) { throw "'$target' is not empty. Nothing was changed." }
$vs = & "${env:ProgramFiles(x86)}\Microsoft Visual Studio\Installer\vswhere.exe" -latest -products * -property installationPath
if (-not $vs) { throw 'Visual Studio was not found (vswhere).' }
$cmake = Join-Path $vs 'Common7\IDE\CommonExtensions\Microsoft\CMake\CMake\bin\cmake.exe'
if (-not (Test-Path -LiteralPath $cmake)) { throw "CMake of Visual Studio was not found at $cmake." }
$tools = Get-ChildItem -LiteralPath (Join-Path $vs 'VC\Tools\MSVC') -Directory | Sort-Object Name | Select-Object -Last 1
$work = Join-Path ([IO.Path]::GetTempPath()) ('ample-vlc-' + [guid]::NewGuid().ToString('N').Substring(0, 8))
New-Item -ItemType Directory -Path $work, $target -Force | Out-Null

function Get-Sdk([string]$folder, [string]$what) {
  $include = Join-Path $folder 'sdk\include\vlc\plugins'
  if (-not (Test-Path -LiteralPath (Join-Path $include 'vlc_common.h'))) { throw "$what`: '$folder' has no sdk\include\vlc\plugins\vlc_common.h." }
  return $include
}

# an MSVC import library for a libvlccore.dll, from its export table (machine x86 or x64)
function New-ImportLib([string]$dll, [string]$folder, [string]$machine = 'x86') {
  $bin = Join-Path $tools.FullName "bin\Hostx64\$machine"
  $lines = & (Join-Path $bin 'dumpbin.exe') /nologo /exports $dll
  $names = foreach ($line in $lines) { if ($line -match '^\s+\d+\s+[0-9A-F]+\s+[0-9A-F]{8}\s+(\S+)') { $Matches[1] } }
  if (@($names).Count -lt 100) { throw "Too few exports read from $dll ($(@($names).Count))." }
  $def = Join-Path $folder 'libvlccore.def'
  Set-Content -LiteralPath $def -Value (@('LIBRARY libvlccore.dll', 'EXPORTS') + @($names)) -Encoding ascii
  $lib = Join-Path $folder 'libvlccore.lib'
  & (Join-Path $bin 'lib.exe') /nologo "/machine:$machine" "/def:$def" "/out:$lib" | Out-Null
  if ($LASTEXITCODE -ne 0) { throw "lib.exe could not make the $machine import library." }
  return $lib
}

function Build-Plugin([string]$name, [string]$arch, [string]$include, [string]$lib) {
  $build = Join-Path $work $name
  $configure = @('-S', (Join-Path $repo 'native\vlc'), '-B', $build, '-A', $arch, "-DVLC_SDK_INCLUDE=$include", "-DVLCCORE_LIBRARY=$lib")
  if ($Version) { $configure += "-DAMPLE_VERSION=$Version" }
  & $cmake @configure | Out-Null
  if ($LASTEXITCODE -ne 0) { throw "cmake could not configure $name." }
  & $cmake --build $build --config Release --target amplet_plugin | Out-Null
  if ($LASTEXITCODE -ne 0) { throw "the plugin for $name did not build." }
  $dll = Join-Path $build 'Release\libamplet_plugin.dll'
  $to = Join-Path $target "plugins\$name"
  New-Item -ItemType Directory -Path $to -Force | Out-Null
  Copy-Item -LiteralPath $dll -Destination $to
  "built $name"
}

try {
  if (Test-Path -LiteralPath (Join-Path $Vlc3 'sdk\lib\libvlccore.lib')) {
    Build-Plugin 'vlc3-x64' 'x64' (Get-Sdk $Vlc3 'VLC 3 64-bit') (Join-Path $Vlc3 'sdk\lib\libvlccore.lib')
  }
  elseif ($Vlc3x86) {
    # the 64-bit .7z of VLC 3 may come without its sdk: the headers of one VLC 3 release are the same for both machines, the import library is
    # made from the exports of the 64-bit libvlccore.dll
    $lib = New-ImportLib (Join-Path $Vlc3 'libvlccore.dll') (New-Item -ItemType Directory -Path (Join-Path $work 'implib-x64')).FullName 'x64'
    Build-Plugin 'vlc3-x64' 'x64' (Get-Sdk $Vlc3x86 'VLC 3 32-bit (headers for the 64-bit build)') $lib
  }
  else { throw "VLC 3 64-bit: '$Vlc3' has no sdk\lib\libvlccore.lib; give -Vlc3x86 for the headers." }
  if ($Vlc3x86) {
    $lib = New-ImportLib (Join-Path $Vlc3x86 'libvlccore.dll') (New-Item -ItemType Directory -Path (Join-Path $work 'implib-x86')).FullName
    Build-Plugin 'vlc3-x86' 'Win32' (Get-Sdk $Vlc3x86 'VLC 3 32-bit') $lib
  }
  else { 'VLC 3 32-bit: no folder given, left out' }
  if ($Vlc4) { Build-Plugin 'vlc4-x64' 'x64' (Get-Sdk $Vlc4 'VLC 4 64-bit') (Join-Path $Vlc4 'sdk\lib\libvlccore.lib') }
  else { 'VLC 4 64-bit: no folder given, left out' }
  $hostOut = Join-Path $target 'ample'
  & dotnet publish (Join-Path $repo 'src\Ample.Playback.HostApp') -c Release -r win-x64 --self-contained -p:PublishSingleFile=true `
    -p:IncludeNativeLibrariesForSelfExtract=true -o $hostOut --nologo -v q
  if ($LASTEXITCODE -ne 0) { throw 'the host did not build.' }
  Get-ChildItem -LiteralPath $hostOut -File | Where-Object { $_.Extension -in '.pdb', '.xml' } | Remove-Item
  "built $target"
}
finally { Remove-Item -LiteralPath $work -Recurse -Force -ErrorAction SilentlyContinue }
