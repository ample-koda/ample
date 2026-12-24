#!/bin/sh
# ample-serendipity: starts Serendipity, the native Windows Studio of AMPLE, under Wine (package ample-serendipity, tools/build-serendipity-deb.sh).
#
#   ample-serendipity [option of Serendipity, with its files]
#   ample-serendipity --check     says what it finds (Wine, screen, sound, fonts, packs) and starts nothing
#   ample-serendipity --reset     puts the Wine environment of Serendipity aside after a question; the next start makes a new one
#
# The Wine environment ("prefix") is made on the first start, per person, in ~/.local/share/ample-serendipity/wine: installing the package runs nothing.
# It is not ~/.wine, so other Windows programs of the person are never touched. It is brought up to date when Wine or the package changes, and
# repaired when a part of it is gone. What belongs to the person is not in it: projects are in ~/Music, and the settings, library and packs in
# ~/.local/share/ample-serendipity/data. An environment that was in use is never deleted, only renamed.
# Two locks: setup.lock is held while the environment is made, checked or put aside; run.lock is held (shared) by every running Serendipity. Every
# program that Wine starts, and its wineserver, inherits that open file, so the lock goes only when the last of them ends.
# Works on a desktop and in WSL 2 with WSLg (which gives the screen and the sound). Nothing here needs root, and root is refused.
set -eu

APP=/usr/lib/ample-serendipity
EXE=$APP/Ample.Serendipity.exe
SETUP=1   # raise it when setup_prefix changes: every prefix is then set up again (nothing in it is removed)
PACKS=/usr/share/ample/packs

say() { printf 'ample-serendipity: %s\n' "$*" >&2; }
die() { say "$*"; exit 1; }

# ---- where everything is
[ -n "${HOME:-}" ] && [ -d "$HOME" ] || die "there is no home folder (HOME is '${HOME:-}')."
case "${XDG_DATA_HOME:-}" in /*) BASE=$XDG_DATA_HOME/ample-serendipity ;; *) BASE=$HOME/.local/share/ample-serendipity ;; esac
WINEPREFIX=$BASE/wine
LOG=$BASE/wine.log
NEW=$BASE/wine.new       # where a new environment is made; Serendipity never runs in it, so it may be deleted
DATA=$BASE/data          # settings, sample library and packs of Serendipity (its folder AppData/Local/ample is a link to it)
STAMP=$BASE/setup-done
QUIET=15   # seconds that the background programs of Wine get to end after Serendipity was closed

WSL=no
if [ -r /proc/sys/kernel/osrelease ]; then
  case "$(cat /proc/sys/kernel/osrelease)" in
    *WSL2*|*microsoft-standard*) WSL=2 ;;
    *Microsoft*) WSL=1 ;;
  esac
fi

# Ubuntu's own Wine: the loader itself (24.04, then 26.04 and Debian), because the wrapper /usr/bin/wine asks for the 32-bit Wine at every
# start (Serendipity is 64-bit and does not need it). The wineserver is next to it.
WINE=""
for candidate in /usr/lib/wine/wine64 /usr/lib/x86_64-linux-gnu/wine/wine; do
  if [ -x "$candidate" ]; then WINE=$candidate; break; fi
done

# ---- the screen and the sound (WSLg sets these for a login shell; su, sudo -u, cron and ssh lose them)
if [ "$WSL" = 2 ]; then
  if [ -z "${DISPLAY:-}" ] && [ -S /tmp/.X11-unix/X0 ]; then DISPLAY=:0; export DISPLAY; fi
  if [ -z "${PULSE_SERVER:-}" ] && [ -S /mnt/wslg/PulseServer ]; then PULSE_SERVER=unix:/mnt/wslg/PulseServer; export PULSE_SERVER; fi
fi

# Wine of Debian and Ubuntu keeps its sockets in /run/user/<id>. Where that is missing (WSL without systemd, su, a container) it takes TMPDIR,
# and with TMPDIR set it stops at once with "free(): invalid pointer" (it frees the text of the environment). Without TMPDIR it takes /tmp, which works.
RUN_DIR=/run/user/$(id -u)
if [ ! -d "$RUN_DIR" ]; then unset TMPDIR; fi

wine_version() { WINEDEBUG=-all WINEPREFIX=$WINEPREFIX "$WINE" --version 2>/dev/null || echo unknown; }
# what a finished environment has: both registry files (64-bit, with our fonts), the system DLLs and drive C. A stamp alone proves nothing.
# The functions below work on $WINEPREFIX, which is the environment itself or, in a subshell, the new one.
prefix_ok() {
  [ -d "$WINEPREFIX/dosdevices/c:/" ] && [ -s "$WINEPREFIX/drive_c/windows/system32/kernel32.dll" ] || return 1
  grep -q '^#arch=win64' "$WINEPREFIX/system.reg" 2>/dev/null && grep -q '"Segoe UI"="Selawik"' "$WINEPREFIX/user.reg" 2>/dev/null
}
package_version() { sed -n 's/.*"version": "\([^"]*\)".*/\1/p' "$APP/install.json" 2>/dev/null || true; }

check() {
  bad=0
  ok() { printf 'ok       %s\n' "$*"; }
  no() { printf 'missing  %s\n' "$*"; bad=1; }
  note() { printf 'note     %s\n' "$*"; }
  ok "ample-serendipity $(package_version)"
  case "$WSL" in no) ok "Linux (not WSL)" ;; 1) no "WSL 2: this is WSL 1; run in Windows: wsl --set-version <distribution> 2" ;; 2) ok "WSL 2" ;; esac
  if [ "$(id -u)" -eq 0 ]; then no "a normal user: this is root"; fi
  if [ -n "$WINE" ]; then ok "Wine: $(wine_version) ($WINE)"; else no "Wine (sudo apt install wine64)"; fi
  if [ -n "${DISPLAY:-}" ]; then ok "screen: DISPLAY=$DISPLAY"
  elif [ "$WSL" = 2 ]; then no "screen: WSLg gives none (run in Windows: wsl --update, then wsl --shutdown)"
  else no "screen: DISPLAY is not set (start it from a desktop session)"; fi
  if [ -n "${PULSE_SERVER:-}" ]; then ok "sound: PULSE_SERVER=$PULSE_SERVER"
  elif [ -S "${XDG_RUNTIME_DIR:-$RUN_DIR}/pulse/native" ]; then ok "sound: ${XDG_RUNTIME_DIR:-$RUN_DIR}/pulse/native"
  else note "sound: no PulseAudio or PipeWire socket found; Serendipity opens, but may play nothing"; fi
  if [ ! -d "$RUN_DIR" ]; then note "$RUN_DIR does not exist; Wine keeps its sockets in /tmp"
  elif [ -w "$RUN_DIR" ]; then ok "runtime folder: $RUN_DIR"
  else no "a writable $RUN_DIR (sudo chown $(id -u) $RUN_DIR)"; fi
  for family in Selawik Symbols 'Liberation Sans' 'Liberation Mono' 'Cascadia Mono' Symbola; do
    if fc-list ":family=$family" family | grep -q .; then ok "font: $family"; else no "font: $family"; fi
  done
  if [ -d "$PACKS" ]; then ok "machine-wide packs: $PACKS"; else note "no machine-wide packs (sudo apt install ample-soundfont ample-sample-packs)"; fi
  if [ -f "$STAMP" ] && prefix_ok; then ok "Wine environment: $WINEPREFIX"
  elif [ -e "$WINEPREFIX" ]; then note "the Wine environment is not complete; the next start repairs it: $WINEPREFIX"
  else note "the Wine environment is made on the first start: $WINEPREFIX"; fi
  for old in "$WINEPREFIX".old-* "$WINEPREFIX".broken-*; do
    if [ -d "$old" ]; then note "an older Wine environment is kept here; delete it when you miss nothing: $old"; fi
  done
  return $bad
}

case "${1:-}" in
  --check) check && exit 0 || exit 1 ;;
  -h|--help) sed -n '4,6p' "$0" | sed 's/^# \{0,1\}//'; exit 0 ;;
esac

# ---- what must be right before Wine starts
[ "$(id -u)" -ne 0 ] || die "do not run it as root: Wine would write files of root in your home folder. Use your own account (in WSL: wsl -u <name>)."
[ ! -d "$RUN_DIR" ] || [ -w "$RUN_DIR" ] || die "$RUN_DIR is not yours, and Wine needs it. Run: sudo chown $(id -u) $RUN_DIR"

WINELOADER=$WINE; export WINEPREFIX WINELOADER
WINEARCH=win64; export WINEARCH
WINEDEBUG=${WINEDEBUG:--all}; export WINEDEBUG

# ---- the locks (9: setup.lock, 8: run.lock; opened once, and closed for every program that is only a helper)
open_locks() { exec 9>"$BASE/setup.lock" 8>"$BASE/run.lock"; }

# tells whether the environment is free: 0 nothing uses it, 1 something does, 2 it cannot tell. It asks the lock of Serendipity and the wineserver of the
# environment. It never stops anything: closing a program, and saving in it, is up to the person. Call it with setup.lock held; it then keeps run.lock.
nothing_runs() {
  flock -x -w "$1" 8 || return 1
  server_ended "$WINEPREFIX" "$1"
}
server_ended() {
  [ -d "$1" ] || return 0
  [ -n "$WINE" ] && [ -x "${WINE%/*}/wineserver" ] || return 2
  code=0
  WINEPREFIX=$1 timeout "$2" "${WINE%/*}/wineserver" -w 8>&- 9>&- 2>/dev/null || code=$?
  case $code in 0) return 0 ;; 124) return 1 ;; *) return 2 ;; esac
}

# prints the AMPLE files of a person inside the environment (.ample, .amplet, .ampletx, .amplec, .ampleseq and so on); fails when it could not look everywhere (find does not follow links to other folders)
projects_inside() { find "$WINEPREFIX/" -name '*.ample*' -print 2>/dev/null; }

keep_projects() {
  if ! inside=$(projects_inside); then
    die "$WINEPREFIX could not be searched completely, so a project may be inside it. Nothing was changed. Look at: find '$WINEPREFIX' -name '*.ample*'"
  fi
  [ -n "$inside" ] || return 0
  say "these projects or songs are inside the Wine environment; move them to a folder of your own first. Nothing was changed."
  printf '%s\n' "$inside" | sed 's,/\.ample$,,' >&2
  exit 1
}

# Serendipity keeps its settings, library and packs in AppData/Local/ample. A real folder there (Wine, or a package before this rule, made it) is moved to
# $DATA and becomes a link, so the environment holds nothing that cannot be made again. When both exist, neither is touched but the second is renamed.
save_data() {
  inside=$WINEPREFIX/drive_c/users/$(id -un)/AppData/Local/ample
  if [ -L "$inside" ] || [ ! -e "$inside" ]; then return 0; fi
  target=$DATA
  rmdir "$DATA" 2>/dev/null || true           # an empty one is no reason to keep two
  if [ -e "$DATA" ] || [ -L "$DATA" ]; then
    target=$DATA.from-wine-$(date +%Y%m%d-%H%M%S)
    say "note: there were two folders with settings; the one of the Wine environment is now $target"
  fi
  mv -T -- "$inside" "$target"
}

if [ "${1:-}" = --reset ]; then
  if [ ! -d "$BASE" ]; then say "there is nothing to reset."; exit 0; fi
  open_locks
  flock -w "$QUIET" 9 || die "Serendipity is being prepared right now. Nothing was changed; try again later."
  if [ ! -e "$WINEPREFIX" ] && [ ! -L "$WINEPREFIX" ]; then rm -f -- "$STAMP"; say "there is nothing to reset."; exit 0; fi
  code=0
  nothing_runs "$QUIET" || code=$?
  old=$WINEPREFIX.old-$(date +%Y%m%d-%H%M%S)
  if [ "$code" -eq 1 ]; then
    say "Serendipity, or another program in its Wine environment, is running. Save your work and close it first. Nothing was changed."
    die "Is no window left? Then restart the computer (in WSL: wsl --shutdown in Windows) and try again."
  elif [ "$code" -ne 0 ]; then
    say "Wine is missing or damaged, and without it nobody can tell whether a program still runs in the environment. Nothing was changed."
    say "Run: sudo apt install --reinstall wine64    and then this command again."
    die "Or restart the computer, start nothing of Wine, and put it aside yourself: mv '$WINEPREFIX' '$old'"
  fi
  keep_projects
  say "this puts the Wine environment aside; the next start makes a new one. Projects, settings, library and packs stay."
  printf 'Put %s aside? [y/N] ' "$WINEPREFIX"
  read -r answer || answer=""
  case "$answer" in y|Y|yes) ;; *) say "nothing was changed."; exit 0 ;; esac
  # Serendipity could not start while the question was open (setup.lock), but another program could
  nothing_runs "$QUIET" || die "a program was started in the Wine environment. Close it first. Nothing was changed."
  save_data || die "the settings and library of Serendipity could not be taken out of $WINEPREFIX. Nothing was put aside."
  rm -f -- "$STAMP"
  mv -T -- "$WINEPREFIX" "$old" || die "$WINEPREFIX could not be renamed."
  say "done. The old one is in $old"
  say "delete it when you miss nothing: rm -r '$old'"
  exit 0
fi

[ "$WSL" != 1 ] || die "this is WSL 1, which has no screen and no sound. Run in Windows: wsl --set-version <distribution> 2"
[ -n "$WINE" ] || die "Wine was not found. Run: sudo apt install wine64"
[ -f "$EXE" ] || die "$EXE is missing. Run: sudo apt install --reinstall ample-serendipity"
if [ -z "${DISPLAY:-}" ]; then
  if [ "$WSL" = 2 ]; then die "there is no screen. WSLg gives it: run in Windows 'wsl --update' and then 'wsl --shutdown', and open Ubuntu again."; fi
  die "there is no screen (DISPLAY is not set). Start it from a desktop session."
fi

mkdir -p "$BASE"
chmod 700 "$BASE"

# ---- the Wine environment
setup_prefix() {
  # no questions about Mono and Gecko (Serendipity carries its own .NET), no entries of Wine in the start menu
  WINEDLLOVERRIDES='mscoree=d;mshtml=d;winemenubuilder.exe=d' timeout 600 "$WINE" wineboot -u >>"$LOG" 2>&1 || return 1
  # the Windows fonts are not free: Wine answers their names with free fonts that this package brings or depends on; nothing is renamed or copied
  timeout 120 "$WINE" regedit /S "Z:$(printf '%s' "$APP/wine.reg" | tr / '\\')" >>"$LOG" 2>&1 || return 1
  # the registry is on the disk only when the wineserver has ended
  timeout 120 "${WINE%/*}/wineserver" -w >>"$LOG" 2>&1 || return 1
  # with a full disk Wine leaves the older file and still says that all went well
  if grep -q 'could not save' "$LOG"; then return 1; fi
  prefix_ok || return 1
  own_folder Music && own_folder Documents && save_data && link_data
}

link_data() {
  inside=$WINEPREFIX/drive_c/users/$(id -un)/AppData/Local/ample
  if [ -L "$inside" ]; then return 0; fi
  mkdir -p "$DATA" "${inside%/*}" && ln -s "$DATA" "$inside"
}

# makes a new environment next to the old one and swaps it in when it is ready, so a failure or a power cut at any moment leaves the old one whole: in
# its place, or (between the two renames) under the name that was said just before.
new_prefix() {
  server_ended "$NEW" 120 || return 1       # of a start that was broken off
  rm -rf --one-file-system -- "$NEW" || return 1
  : > "$LOG"                                # only now: the wineserver of that start could still write into it
  save_data || return 1                     # before the new one, which makes an empty $DATA when there is none
  ( WINEPREFIX=$NEW; setup_prefix ) || return 1
  if [ ! -e "$WINEPREFIX" ] && [ ! -L "$WINEPREFIX" ]; then mv -T -- "$NEW" "$WINEPREFIX"; return; fi
  aside=$WINEPREFIX.broken-$(date +%Y%m%d-%H%M%S)
  say "the Wine environment was damaged; a new one was made. Projects and settings stay. The old one is kept in $aside"
  mv -T -- "$WINEPREFIX" "$aside" || return 1
  mv -T -- "$NEW" "$WINEPREFIX" || { mv -T -- "$aside" "$WINEPREFIX"; return 1; }
}

# an environment that is there is brought up to date in place; only when Wine cannot do that and a part is really gone, it is replaced
prepare() {
  if [ -d "$WINEPREFIX" ]; then
    if setup_prefix; then return 0; fi
    if prefix_ok; then return 1; fi
    server_ended "$WINEPREFIX" 120 || return 1
    mv -- "$LOG" "$LOG.first" && : > "$LOG" || return 1
  fi
  new_prefix
}

# Wine links Music and Documents of its user to those of the person, but only when they exist (WSL has none): then a project would be made
# inside the Wine environment, where nobody looks and --reset puts it aside. So the folder is made, and an empty stand-in of Wine becomes a link to it.
own_folder() {
  inside=$WINEPREFIX/drive_c/users/$(id -un)/$1
  if [ -L "$inside" ]; then return 0; fi
  mkdir -p "$HOME/$1" || return 1
  if [ -d "$inside" ] && ! rmdir "$inside" 2>/dev/null; then say "note: $inside holds files; it is left as it is."; return 0; fi
  mkdir -p "$(dirname "$inside")" && ln -s "$HOME/$1" "$inside"
}

# the stamp says for which set-up, Wine and package the environment was made. It is taken away before a set-up and written, in one step, only after a good one.
WANT="$SETUP|$(wine_version)|$(package_version)"
open_locks
if ! flock -n 9; then
  say "waiting for another start or a reset of Serendipity ..."
  flock 9
fi
if [ "$(cat "$STAMP" 2>/dev/null || true)" != "$WANT" ] || ! prefix_ok; then
  # a start that was broken off (Ctrl+C) may still be busy in the background: that takes up to a minute
  nothing_runs 60 || die "Serendipity or Wine was updated, or its environment is damaged, while a program in it is still running. Close that program and start again."
  say "preparing the Wine environment (only the first time, after an update or for a repair; about a minute) ..."
  rm -f -- "$STAMP"
  : > "$LOG"
  prepare 8>&- 9>&- || die "Wine could not be prepared; see $LOG"
  printf '%s\n' "$WANT" > "$STAMP.new"
  mv -- "$STAMP.new" "$STAMP"
fi
# From exclusive to shared is not one step for the kernel, but everyone who wants it exclusive must hold setup.lock first, and that is still ours.
# Serendipity gets this open file, so the lock lives as long as it does.
flock -s 8
exec 9>&-

# the packs that apt installed machine-wide (ample-soundfont, ample-sample-packs) are searched too
if [ -d "$PACKS" ]; then AMPLE_PACKS="${AMPLE_PACKS:+$AMPLE_PACKS;}Z:$(printf '%s' "$PACKS" | tr / '\\')"; export AMPLE_PACKS; fi
# a DOTNET_ROOT of the Linux .NET means nothing to the Windows program: it has its own runtime next to it
unset DOTNET_ROOT DOTNET_ROOT_X64 DOTNET_STARTUP_HOOKS 2>/dev/null || true
WINEDLLOVERRIDES="winemenubuilder.exe=d${WINEDLLOVERRIDES:+;$WINEDLLOVERRIDES}"; export WINEDLLOVERRIDES

# Wine reads the names of Linux in the character set of the locale: without UTF-8 (LANG=C, or a locale that is not installed) every accent breaks
if [ "$(locale charmap 2>/dev/null || true)" != UTF-8 ]; then unset LC_ALL; LC_CTYPE=C.UTF-8; export LC_CTYPE; fi

# The arguments, as Serendipity reads them (App.xaml.cs; install/tests/serendipity-build-test.sh compares the two lists): p is a file or folder, w a word.
case "${1:-}" in
  --selftest|--bench|--bench-ui|--bench-gpu|--mcp) kinds="p p" ;;   # <folder> <file or folder>
  --bench-song|--bench-long) kinds="p" ;;
  --shot) kinds="p p w" ;;                                          # <picture> [project folder] [name of a block]
  -*|'') kinds="" ;;                                                # an option that this script does not know: everything goes on as it is
  *) die "Serendipity opens no file or folder from the command line. Start it without one and open '$1' in its window." ;;
esac

# a path of Linux, there already or not (an output), is made absolute from the folder you are in and given as Wine sees it (Z: is the root of Linux);
# a Windows path (C:\... or \\server\...) stays as it is
windows_path() {
  case "$1" in ''|[A-Za-z]:[\\/]*|\\\\*) printf '%s' "$1"; return ;; esac
  full=$(realpath -m -- "$1") || die "'$1' is not a path."
  case "$full" in *[\\:*?\"\<\>\|]*) die "Windows programs cannot use the characters \\ : * ? \" < > | in a name: $full" ;; esac
  printf 'Z:%s' "$(printf '%s' "$full" | tr / '\\')"
}

count=$#
position=0
while [ "$position" -lt "$count" ]; do
  arg=$1; shift; position=$((position + 1))
  if [ "$position" -gt 1 ]; then
    case "$kinds" in p*) arg=$(windows_path "$arg") || exit 1 ;; esac
    kinds=${kinds#?}; kinds=${kinds# }
  fi
  set -- "$@" "$arg"
done
exec "$WINE" "$EXE" "$@"
