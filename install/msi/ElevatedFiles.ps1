# The list of the files that the elevated copy of the Tune-up wizard may put into Program Files (security finding 179): one file a line, its SHA-256,
# its length and its path in the AMPLE folder, with two spaces between them. build-msi.ps1 writes it into Ample.Setup.exe (SetupFiles.cs reads it there).

# $Source: the staged AMPLE folder (spec and docs); $Vlc: the staged folder of the VLC plugin, which is installed as vlc-plugin
function Get-ElevatedFileList([string]$Source, [string]$Vlc) {
  foreach ($part in @(@{ Root = (Join-Path $Source 'spec'); As = 'spec' }, @{ Root = (Join-Path $Source 'docs'); As = 'docs' }, @{ Root = $Vlc; As = 'vlc-plugin' })) {
    if (-not (Test-Path -LiteralPath $part.Root -PathType Container)) { throw "The folder '$($part.Root)' for the list of files was not found." }
    $root = (Resolve-Path -LiteralPath $part.Root).Path.TrimEnd('\', '/')
    foreach ($file in Get-ChildItem -LiteralPath $root -File -Recurse -Force | Sort-Object FullName) {
      $relative = $file.FullName.Substring($root.Length + 1).Replace('\', '/')
      (Get-FileHash -LiteralPath $file.FullName -Algorithm SHA256).Hash.ToLowerInvariant() + '  ' + $file.Length + '  ' + $part.As + '/' + $relative
    }
  }
}
