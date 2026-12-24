#!/bin/sh
# Builds the Debian package `ample-serendipity`: Serendipity, the native Windows Studio of AMPLE, for Ubuntu 24.04 and later through Wine.
#
#   sh tools/build-serendipity-deb.sh --version 0.3.0 --out <folder> [--cache <folder>] [--studio <publish folder>] [--licence <LICENSE>]
#
# It runs on Linux and needs the .NET SDK (the Studio is cross-compiled for Windows), curl, unzip and dpkg-deb.
# --cache keeps the downloads between builds; --studio takes a finished `dotnet publish` of src/Ample.Serendipity and builds nothing.
# The package holds the Studio, its own Windows .NET runtime, two free fonts, a start script (install/linux/ample-serendipity.sh) and a menu entry.
# Wine and the other fonts are packages of Ubuntu that it depends on. Every download is checked against a pinned SHA-256.
# Like the other packages there are no maintainer scripts: the start script makes the Wine environment of a person on the first start.
set -eu

# the Windows .NET runtime that travels with the Studio (MIT). Raise the version and both digests together.
DOTNET_VERSION=9.0.23
CORE_SHA256=f0aff34102e82c2fee9831a7eca69aad1a15bdbc149b75e790b9e79344f6da1c
DESKTOP_SHA256=4520b1405b199d371ff43c62ab02663158785ca73750930aa19e3e9a65b1c90c
# the third-party notices of WPF and Windows Forms at the tag of that version (raise them together with it)
WPF_NOTICES_SHA256=d23dba2fee20c6b59d8f7088ee9ed372459c952a319b7ca90f3eec370cc76eb9
WINFORMS_NOTICES_SHA256=5a412b38efae0b162dc0893b319023f4cd14a8985a0f9f9ae01ac052b37a36eb
# Selawik (SIL OFL 1.1): the free font with the metrics of Segoe UI
SELAWIK_URL=https://github.com/microsoft/Selawik/releases/download/1.01/Selawik_Release.zip
SELAWIK_SHA256=3f62c51e05e3b5a1e6241cf92a371f0be2ea1183aa87b30718bbd40832a8d423
# Uno.Fonts.Fluent (Apache-2.0): the icons of Segoe MDL2 Assets and Segoe Fluent Icons at the same code points; its family is called Symbols
SYMBOLS_VERSION=2.10.1
SYMBOLS_SHA256=87a289a9816db39187c5e2af8d4f109e0cddc92833f128631c0403d0febf5747

VERSION=""; OUT=""; CACHE=""; STUDIO=""; LICENCE=""
HERE="$(cd "$(dirname "$0")" && pwd)"
REPO="$(dirname "$HERE")"
. "$HERE/deb-reproducible.sh"

die() { printf 'build-serendipity-deb: %s\n' "$*" >&2; exit 1; }
need() { command -v "$1" >/dev/null 2>&1 || die "'$1' is required but was not found."; }

while [ $# -gt 0 ]; do
  case "$1" in
    --version) [ $# -ge 2 ] || die "--version needs a value"; VERSION="$2"; shift 2 ;;
    --out) [ $# -ge 2 ] || die "--out needs a value"; OUT="$2"; shift 2 ;;
    --cache) [ $# -ge 2 ] || die "--cache needs a value"; CACHE="$2"; shift 2 ;;
    --studio) [ $# -ge 2 ] || die "--studio needs a value"; STUDIO="$2"; shift 2 ;;
    --licence|--license) [ $# -ge 2 ] || die "$1 needs a value"; LICENCE="$2"; shift 2 ;;
    -h|--help) sed -n '2,10p' "$0" | sed 's/^# \{0,1\}//'; exit 0 ;;
    *) die "Unknown option: $1" ;;
  esac
done
for tool in curl unzip tar dpkg-deb sha256sum md5sum xargs find mktemp awk sed od tr head tail; do need "$tool"; done
[ -n "$STUDIO" ] || need dotnet

# everything that can be refused is checked before anything is built (the same version rules as build-deb.sh)
case "$VERSION" in
  [0-9]*) case "$VERSION" in *[!0-9A-Za-z.+-]*|*..*) die "'$VERSION' is not a version." ;; esac ;;
  *) die "--version is required and must start with a digit." ;;
esac
DEBVERSION="$(printf '%s' "$VERSION" | sed 's/-/~/')"
[ -n "$OUT" ] || die "--out is required."
LICENCE="${LICENCE:-$REPO/LICENSE}"
[ -f "$LICENCE" ] || die "--licence '$LICENCE' is not a file."
if [ -n "$STUDIO" ]; then
  [ -d "$STUDIO" ] && [ ! -L "$STUDIO" ] && [ -f "$STUDIO/Ample.Serendipity.exe" ] || die "--studio must be a folder with Ample.Serendipity.exe (not a link)."
fi

umask 022
TMP="$(mktemp -d)"
trap 'rm -rf "${TMP:?}"' EXIT
trap 'exit 1' INT TERM
CACHE="${CACHE:-$TMP/cache}"
mkdir -p "$CACHE" "$TMP/fetch"

# fetch <url> <file name> <sha256>: prints the path; a cached file is checked again, and only a checked file gets into the cache
fetch() {
  if [ ! -f "$CACHE/$2" ] || [ "$(sha256sum "$CACHE/$2" | cut -d ' ' -f 1)" != "$3" ]; then
    curl -fsSL --proto '=https' --retry 3 -o "$TMP/fetch/$2" "$1" || die "could not download $1"
    [ "$(sha256sum "$TMP/fetch/$2" | cut -d ' ' -f 1)" = "$3" ] || die "$1 does not match the pinned SHA-256; no package was built."
    mv "$TMP/fetch/$2" "$CACHE/$2"
  fi
  printf '%s\n' "$CACHE/$2"
}
NUGET=https://api.nuget.org/v3-flatcontainer
CORE_ID=microsoft.netcore.app.runtime.win-x64
DESKTOP_ID=microsoft.windowsdesktop.app.runtime.win-x64
echo "downloads: the Windows .NET runtime $DOTNET_VERSION and two fonts"
CORE="$(fetch "$NUGET/$CORE_ID/$DOTNET_VERSION/$CORE_ID.$DOTNET_VERSION.nupkg" "netcore-$DOTNET_VERSION.nupkg" "$CORE_SHA256")"
DESKTOP="$(fetch "$NUGET/$DESKTOP_ID/$DOTNET_VERSION/$DESKTOP_ID.$DOTNET_VERSION.nupkg" "windowsdesktop-$DOTNET_VERSION.nupkg" "$DESKTOP_SHA256")"
NOTICES=https://raw.githubusercontent.com/dotnet
WPF_NOTICES="$(fetch "$NOTICES/wpf/v$DOTNET_VERSION/THIRD-PARTY-NOTICES.TXT" "wpf-notices-$DOTNET_VERSION.txt" "$WPF_NOTICES_SHA256")"
WINFORMS_NOTICES="$(fetch "$NOTICES/winforms/v$DOTNET_VERSION/THIRD-PARTY-NOTICES.TXT" "winforms-notices-$DOTNET_VERSION.txt" "$WINFORMS_NOTICES_SHA256")"
SELAWIK="$(fetch "$SELAWIK_URL" selawik-1.01.zip "$SELAWIK_SHA256")"
SYMBOLS="$(fetch "$NUGET/uno.fonts.fluent/$SYMBOLS_VERSION/uno.fonts.fluent.$SYMBOLS_VERSION.nupkg" "uno-fonts-fluent-$SYMBOLS_VERSION.nupkg" "$SYMBOLS_SHA256")"

# copy_tree <from> <to> <tar arguments>: through a file and not a pipe, because sh sees only the end of a pipe: a tar that stops halfway would go unseen
copy_tree() {
  from=$1; to=$2; shift 2
  tar -C "$from" -cf "$TMP/tree.tar" "$@" || die "could not read everything in $from; no package was built."
  tar -C "$to" -xf "$TMP/tree.tar" || die "could not copy $from; no package was built."
  rm -f "$TMP/tree.tar"
}

ROOT="$TMP/root"
APP="$ROOT/usr/lib/ample-serendipity"
DOC="$ROOT/usr/share/doc/ample-serendipity"
FONTS="$ROOT/usr/share/fonts/truetype/ample-serendipity"
mkdir -p "$ROOT/DEBIAN" "$APP" "$DOC" "$FONTS" "$ROOT/usr/bin" "$ROOT/usr/share/applications"

# ---- the Studio
if [ -z "$STUDIO" ]; then
  echo "building Serendipity for win-x64 (a few minutes)"
  STUDIO="$TMP/studio"
  dotnet publish "$REPO/src/Ample.Serendipity/Ample.Serendipity.csproj" -c Release -r win-x64 --no-self-contained -o "$STUDIO" -nologo -v q
fi
# without the debug symbols, the API docs and the 32-bit LAME dll (as install/msi/build-studio.ps1), and without the folders that are filled below
copy_tree "$STUDIO" "$APP" --exclude='*.pdb' --exclude='*.xml' --exclude=libmp3lame.32.dll \
  --exclude=./runtime --exclude=./spec --exclude=./docs --exclude=./web --exclude=./plugins --exclude=./content .
# what the Studio reads next to itself, with the same choices as tools/package.ps1; web/ is left out: it is the browser studio, which Serendipity does not use
copy_tree "$REPO" "$APP" --exclude=docs/sketch --exclude=plugins/echo --exclude=plugins/flaky --exclude=plugins/analysis-fake --exclude=node_modules \
  spec docs plugins content
for need in Ample.Serendipity.exe Ample.Serendipity.dll NAudio.Lame.dll libmp3lame.64.dll spec/version.json; do
  [ -f "$APP/$need" ] || die "$need is missing from the Studio."
done

# ---- its .NET runtime: the folder "runtime" next to the program is where its host looks first (AppHostRelativeDotNet)
mkdir "$TMP/core" "$TMP/desktop" "$TMP/selawik" "$TMP/symbols"
unzip -q "$CORE" -d "$TMP/core"
unzip -q "$DESKTOP" -d "$TMP/desktop"
unzip -q "$SELAWIK" -d "$TMP/selawik"
unzip -q "$SYMBOLS" -d "$TMP/symbols"
FXR="$APP/runtime/host/fxr/$DOTNET_VERSION"
SHARED="$APP/runtime/shared/Microsoft.NETCore.App/$DOTNET_VERSION"
WPF="$APP/runtime/shared/Microsoft.WindowsDesktop.App/$DOTNET_VERSION"
mkdir -p "$FXR" "$SHARED" "$WPF"
cp -R "$TMP/core/runtimes/win-x64/lib/net9.0/." "$TMP/core/runtimes/win-x64/native/." "$SHARED/"
mv "$SHARED/hostfxr.dll" "$FXR/"
cp -R "$TMP/desktop/runtimes/win-x64/lib/net9.0/." "$TMP/desktop/runtimes/win-x64/native/." "$WPF/"
# the licence and the notices of each part. The desktop package has a licence but no notices, so those of WPF and Windows Forms come from their sources.
cp "$TMP/core/LICENSE.TXT" "$APP/runtime/LICENSE.txt"
cp "$TMP/core/THIRD-PARTY-NOTICES.TXT" "$APP/runtime/ThirdPartyNotices.txt"
cp "$TMP/desktop/LICENSE" "$APP/runtime/LICENSE-WindowsDesktop.txt"
cp "$WPF_NOTICES" "$APP/runtime/ThirdPartyNotices-WPF.txt"
cp "$WINFORMS_NOTICES" "$APP/runtime/ThirdPartyNotices-WindowsForms.txt"
for need in "$FXR/hostfxr.dll" "$SHARED/hostpolicy.dll" "$WPF/PresentationFramework.dll" "$WPF/wpfgfx_cor3.dll"; do
  [ -f "$need" ] || die "the .NET runtime lacks ${need##*/}."
done

# ---- the fonts, as they are (nothing renamed or changed)
for weight in selawk selawkb selawkl selawksb selawksl; do cp "$TMP/selawik/$weight.ttf" "$FONTS/"; done
cp "$TMP/symbols/lib/netstandard1.0/Uno.Fonts.Fluent/Fonts/uno-fluentui-assets.ttf" "$FONTS/"

# ---- the start script, the menu entry and the icons
cp "$REPO/install/linux/wine.reg" "$APP/wine.reg"
cp "$REPO/install/linux/ample-serendipity.sh" "$ROOT/usr/bin/ample-serendipity"
cp "$REPO/install/linux/ample-serendipity.desktop" "$ROOT/usr/share/applications/ample-serendipity.desktop"
# ample.ico is a list of PNG files (16 bytes per entry after 6 bytes of head: the length at 8, the place at 12); each one is copied out as it is
ICO="$REPO/install/msi/ample.ico"
number() { od -An -tu4 --endian=little -j "$1" -N 4 "$ICO" | tr -d ' '; }
index=0
for size in 16 24 32 48 64 128 256; do
  icons="$ROOT/usr/share/icons/hicolor/${size}x${size}/apps"
  mkdir -p "$icons"
  length="$(number $((6 + 16 * index + 8)))"
  tail -c "+$(($(number $((6 + 16 * index + 12))) + 1))" "$ICO" | head -c "$length" > "$icons/ample-serendipity.png"
  [ "$(wc -c < "$icons/ample-serendipity.png")" -eq "$length" ] || die "picture $((index + 1)) of ample.ico is cut off."
  width="$(od -An -tu1 -j 18 -N 2 "$icons/ample-serendipity.png" | awk '{ print $1 * 256 + $2 }')"
  [ "$width" = "$size" ] || die "picture $((index + 1)) of ample.ico is '$width' and not $size pixels wide."
  index=$((index + 1))
done
printf '{ "how": "apt", "scope": "system", "channel": "%s", "version": "%s" }\n' \
  "$(case "$VERSION" in *-*) echo unstable ;; *) echo stable ;; esac)" "$VERSION" > "$APP/install.json"

# ---- the licences
{
  cat "$LICENCE"
  printf '\n\n----\nThis package also holds, unchanged:\n\n'
  printf 'the .NET runtime and Windows Desktop runtime %s (MIT, .NET Foundation and Contributors): the LICENSE and ThirdPartyNotices files in /usr/lib/ample-serendipity/runtime\n' "$DOTNET_VERSION"
  printf 'the font Selawik 1.01 (SIL Open Font License 1.1, Microsoft Corporation): LICENSES/selawik.txt\n'
  printf 'the font Uno Fluent UI Assets, family "Symbols", %s (Apache-2.0, Uno Platform): LICENSES/Apache-2.0.txt\n' "$SYMBOLS_VERSION"
  printf '\nEverything else that is in Serendipity: THIRD-PARTY-NOTICES.md. All of it is in /usr/lib/ample-serendipity.\n'
} > "$DOC/copyright"
# next to the program, not in /usr/share/doc: a minimal Ubuntu (a container) installs nothing there but the file copyright
cp "$REPO/THIRD-PARTY-NOTICES.md" "$LICENCE" "$APP/"
cp -R "$REPO/LICENSES" "$APP/LICENSES"

# a link could point outside the package; a control character breaks the lists of dpkg
links="$(find "$ROOT" -type l)" || die "the package folder could not be searched."
[ -z "$links" ] || die "the package would hold a symbolic link: $links"
odd="$(find "$ROOT" -name '*[[:cntrl:]]*')" || die "the package folder could not be searched."
[ -z "$odd" ] || die "the package would hold a file name with a control character."
find "$ROOT/usr" -type f -exec chmod 644 {} +
chmod 755 "$ROOT/usr/bin/ample-serendipity"

SIZE="$(deb_installed_size "$ROOT/usr")"
# wine64 9.0 is the oldest one that was tried (Ubuntu 24.04 has 9.0, 26.04 has 10.0; apt refuses the 6.0 of 22.04).
# No wine32: everything here is 64-bit, so nobody has to add the i386 architecture.
cat > "$ROOT/DEBIAN/control" <<EOF
Package: ample-serendipity
Version: $DEBVERSION
Architecture: amd64
Maintainer: AMPLE packages <packages@ample-koda.dev>
Installed-Size: $SIZE
Section: sound
Priority: optional
Homepage: https://ample-koda.dev
Depends: wine64 (>= 9.0~), fontconfig, fonts-liberation, fonts-cascadia-code, fonts-symbola
Recommends: ample-soundfont, xdg-utils
Suggests: ample-koda, ample-sample-packs
Description: AMPLE Serendipity, the native Studio of AMPLE, through Wine (beta)
 Serendipity is the Windows Studio of AMPLE, songs as reproducible text.
 This package runs it on Ubuntu, and in WSL 2 with WSLg, through Wine,
 which is installed along. The command is ample-serendipity.
 .
 The Wine environment is made on the first start, for each person apart,
 in ~/.local/share/ample-serendipity; ~/.wine is not touched. Installing
 starts nothing. AMPLE is beta: anything may still change.
EOF
# what dpkg --verify reads, step by step for the same reason as copy_tree (no file name holds a line break: checked above)
( cd "$ROOT" && find usr -type f > "$TMP/files" ) || die "the package folder could not be searched."
LC_ALL=C sort "$TMP/files" > "$TMP/files.sorted"
( cd "$ROOT" && xargs -d '\n' md5sum < "$TMP/files.sorted" > DEBIAN/md5sums ) || die "the files could not be summed."
[ "$(wc -l < "$ROOT/DEBIAN/md5sums")" -eq "$(wc -l < "$TMP/files")" ] || die "not every file is in md5sums."
mkdir -p "$OUT"
deb_build "$ROOT" "$OUT/ample-serendipity_${DEBVERSION}_amd64.deb" -Zxz
printf 'built %s\n' "$OUT/ample-serendipity_${DEBVERSION}_amd64.deb"
