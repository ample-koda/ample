<#
.SYNOPSIS
  Builds the plugin glue (src/Ample.Plugins.Glue) for both bitnesses into a folder outside the repository.
.DESCRIPTION
  x64 hosts CLAP and VST3 plugins and 64-bit legacy 2.x plugins; x86 hosts 32-bit legacy plugins such as Delay Lama. Both are self-contained (the .NET runtime is in the folder): almost no
  machine has the 32-bit .NET runtime, and a framework dependent x86 glue stops at start there. The output is what the Studio finds as plugin-glue\x64 and plugin-glue\x86; set AMPLE_PLUGIN_GLUE to
  the folder when it is not in the default place (%LOCALAPPDATA%\ample\plugin-glue).
#>
param([string]$Out = (Join-Path $env:LOCALAPPDATA 'ample\plugin-glue'))
$ErrorActionPreference = 'Stop'
$project = Join-Path $PSScriptRoot '..\src\Ample.Plugins.Glue\Ample.Plugins.Glue.csproj'
foreach ($pair in @(@('win-x64', 'x64'), @('win-x86', 'x86'))) {
    $target = Join-Path $Out $pair[1]
    Write-Host "Building $($pair[0]) into $target"
    dotnet publish $project -c Release -r $pair[0] --self-contained true -o $target
    if ($LASTEXITCODE -ne 0) { throw "The $($pair[0]) build failed." }
}
Write-Host "Done. Glue folder: $Out"
