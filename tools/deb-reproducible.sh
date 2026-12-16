# Sourced by tools/build-deb.sh and tools/build-sample-packs-deb.sh (#2472): the same input gives the same .deb, byte for byte.
# A package whose version stays the same (ample-sample-packs, ample-soundfont) must not get other bytes in the apt pool: the
# file is replaced under the same name, an installed copy gets no update, and a download during the swap fails its hash.
#
# The things that differ between two builds of the same input: the times of the files the build makes (folders, control,
# copyright), the times dpkg-deb writes into the ar and tar headers (it takes SOURCE_DATE_EPOCH when set), and du -sk
# (it counts the blocks of the file system), and the modes the umask gives. All four are fixed here. dpkg-deb sorts the tar entries by name itself.

# a fixed time for every file of a package (2024-01-01 00:00 UTC), unless the caller sets SOURCE_DATE_EPOCH
DEB_EPOCH="${SOURCE_DATE_EPOCH:-1704067200}"
case "$DEB_EPOCH" in ''|*[!0-9]*) printf 'deb-reproducible: SOURCE_DATE_EPOCH must be a whole number of seconds.\n' >&2; exit 1 ;; esac

# Installed-Size in KiB from the sizes of the files (whole KiB per file, as dpkg counts), not from the blocks of this file system
deb_installed_size() {
  find "$1" -type f -printf '%s\n' | awk '{ kib += int(($1 + 1023) / 1024) } END { print kib + 0 }'
}

# deb_build <package root> <out file> [dpkg-deb options...]: every file and folder gets the fixed time, then dpkg-deb builds with it
deb_build() {
  deb_root="$1"; deb_out="$2"; shift 2
  # the modes do not follow the umask of the build: folders 755, files 644, or 755 when they are executable (a link keeps its own)
  chmod -R u+rwX,go+rX,go-w "$deb_root"
  find "$deb_root" -exec touch -h -d "@$DEB_EPOCH" {} +
  SOURCE_DATE_EPOCH="$DEB_EPOCH" dpkg-deb --root-owner-group "$@" --build "$deb_root" "$deb_out" >/dev/null
}
