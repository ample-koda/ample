# Serendipity on Ubuntu and in WSL 2

**Status:** the package is not part of release 0.4.0. In its test on Ubuntu 24.04 a song was built, but drawing the window to a picture crashed under Wine.

Serendipity, the native Studio of AMPLE, is a Windows program (WPF). The Debian package `ample-serendipity` runs it on Ubuntu through Wine:
apt brings Wine and the fonts, and the first start makes everything else. **Beta.**

| System | State |
|---|---|
| Ubuntu 24.04 (Wine 9.0), 26.04 (Wine 10.0), 64-bit PC | supported; the package test was run on both (sound only on 24.04) |
| WSL 2 with WSLg (Windows 11, or Windows 10 with the WSL of the Microsoft Store) and one of these Ubuntu versions | **not tried on a real one yet**; only the kernel name and a missing screen of WSL were imitated. Try the list below |
| Ubuntu 22.04 (Wine 6.0) | refused by apt: its Wine is too old |
| WSL 1 | refused at the start: it has no screen and no sound |
| ARM computers | no package |

## Install

```sh
sudo apt update
sudo apt install ./ample-serendipity_<version>_amd64.deb
ample-serendipity
```

The `./` matters: it makes apt read the file and fetch Wine from Ubuntu. If apt cannot find `wine64`, switch on Ubuntu's own `universe`
part (`sudo add-apt-repository universe`). No 32-bit packages and no other software source are needed.

- Start it as yourself, never with `sudo`. It is also in the menu as *AMPLE Serendipity*.
- The first start takes about 15 seconds to a minute: it makes a Wine environment in `~/.local/share/ample-serendipity/wine`. Your own `~/.wine` is not touched.
- Projects go in your own `~/Music` folder, not inside Wine. In file windows the whole Linux disk is drive `Z:`.
- General MIDI blocks (`gm`) need the SoundFont: `sudo apt install ample-soundfont` from the AMPLE apt repository. Packs in
  `/usr/share/ample/packs` are found by themselves.
- Update: install the newer `.deb` the same way; Serendipity never updates itself. Close it first. The next start prepares Wine again; settings and projects stay.

## Commands

| Command | What it does |
|---|---|
| `ample-serendipity --check` | says what it finds (WSL, Wine, screen, sound, fonts, packs) and starts nothing |
| `ample-serendipity --reset` | for when Wine misbehaves: puts the Wine environment aside after a question, and the next start makes a new one. It deletes nothing, and it does nothing while Serendipity or another program in the environment runs, or when an AMPLE file is inside it |
| `sudo apt remove ample-serendipity`, then `sudo apt autoremove` | removes the program, then Wine if nothing else uses it |

What is where, in `~/.local/share/ample-serendipity`:

| Folder | What it holds |
|---|---|
| `data` | your settings, sample library and downloaded packs; back it up like your projects |
| `wine` | the Wine environment; it can always be made again |
| `wine.old-...`, `wine.broken-...` | older environments that `--reset` or a repair put aside; delete them when you miss nothing (you may have saved a file on drive `C:`) |

All of it stays when the package is removed.

The options of Serendipity work too, such as `--shot picture.png`. A file is named as in Linux: relative to the folder you are in, with spaces and accents,
there already or not. A Windows path (`Z:\home\...`, `\\server\...`) stays as it is. Names with `\ : * ? " < > |` are refused, because Windows programs cannot
use them. Serendipity opens no project from the command line; open it in the window.

## Try it in WSL 2

Every step says what should happen. When one goes wrong, keep the output of `ample-serendipity --check`.

1. In PowerShell: `wsl --update`, then `wsl -l -v`. The distribution must be Ubuntu 24.04 or 26.04 and show version 2.
2. In Ubuntu: install as above. apt must fetch Wine by itself and end without an error.
3. `ample-serendipity --check`: no line begins with `missing`, and the sound line names `/mnt/wslg/PulseServer` or a pulse socket.
4. `ample-serendipity`: after the preparation the window opens on the Windows desktop, with readable text and icons. Close it and start again: now it opens faster.
5. Open the first project and press F5 (Build), then play it: the song is heard, without stutter after the first second.
6. Play in Pulse mode and turn a knob: the sound follows.
7. Type in the editor, drag the window to another size and to a second screen, copy text to and from a Windows program.
8. Close Serendipity, run `wsl --shutdown` in PowerShell, open Ubuntu and start it once more: it starts without preparing again.
9. In the Windows start menu, look for *AMPLE Serendipity* under Ubuntu and start it from there.

## Troubleshooting

| What you see | What to do |
|---|---|
| "there is no screen" in WSL | in PowerShell `wsl --update`, then `wsl --shutdown`; open Ubuntu again |
| "this is WSL 1" | in PowerShell `wsl --set-version <distribution> 2` |
| The window opens but there is no sound | look at the sound line of `--check`; in WSL restart it with `wsl --shutdown` |
| A short stutter just after the first Play | known; it is gone when you play again |
| "the Wine environment was damaged; a new one was made" | nothing is lost: your settings, library and projects are not in it, and the old one is kept under the name in the message |
| "was updated ... while a program in it is still running" | close Serendipity (and other programs you started in its environment) and start again |
| "is running", but there is no window | restart the computer (in WSL `wsl --shutdown` in PowerShell) and try again |
| "Wine is missing or damaged" at `--reset` | `sudo apt install --reinstall wine64`; without it nobody can tell whether a program still runs |
| It does not start | read `~/.local/share/ample-serendipity/wine.log`; run `WINEDEBUG=err+all ample-serendipity` for the messages of Wine |

## What is different from Windows

- The Windows fonts are not free, so Wine answers their names with free ones (Selawik for Segoe UI, Liberation Mono for Consolas, Liberation Sans for Arial). Cascadia Mono, the first choice of the code editor, is free and comes from Ubuntu. Text looks slightly different.
- The window is drawn by the processor, not by the graphics card.
- Not in the package: the hosts for Windows CLAP and VST plugins, and the browser studio (that is `ample serve` of the package `ample-koda`).
- Not tried yet through Wine: MIDI keyboards, recording, MP3 export, the assistant and large songs.

## How it is made

`tools/build-serendipity-deb.sh` builds the package on Linux: it cross-compiles the Studio, adds a Windows .NET runtime and two free fonts (each download
checked by SHA-256), the start script `install/linux/ample-serendipity.sh` and the font replacements `install/linux/wine.reg`. The package has no install
scripts, so installing it runs nothing. The release workflow builds and tests it when `serendipity_deb` is ticked.
