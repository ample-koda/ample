# AMPLE Stairway (the native Windows Studio, alpha)

A native Windows (WPF, .NET 9) Studio for AMPLE. It is not part of `Ample.sln`. It builds and plays songs in its own process with the
engine and the take bank: there is no server. It is an alpha (see Status).

## Build and run

```
dotnet build src/Ample.Stairway
src/Ample.Stairway/bin/Debug/net9.0-windows/Ample.Stairway.exe [project folder]
```

The tests are in `tests/Ample.Stairway.Tests` (`dotnet test tests/Ample.Stairway.Tests`).

## What it has

- Documents: one tab per file; songs have the views Blocks, Source, Arrangement, Piano roll and Mixer (one text, one undo history).
- Panels: Solution Explorer, Toolbox (block types and components), Properties, Error List. They can be hidden from the View menu,
  their size and the window place are kept, and View > Reset window layout puts them back.
- Components: the Toolbox lists the components a song sees, those of the project's `.amplec` files and the built-in ones, with
  every version; adding one writes the import and `pinned@version` when needed. Instances show the template of their own version.
- Playback: build and play (F5), live rebuild, loop range (drag on the Arrangement ruler), per-lane meters in the Mixer.
- Settings: Edit > Settings (Ctrl+,), the recent projects (File > Open recent) and the layout live in
  `%LOCALAPPDATA%\ample\stairway\settings.json`. Errors of the app go to `errors.log` in the same folder.
- Every save goes through the black box (`StudioSession.SaveFileAsync`).

## Shortcuts

| Keys | Action |
| --- | --- |
| F5 / Esc | build and play / stop |
| Space | pause or start |
| Ctrl+S / Ctrl+Shift+S | save / save all |
| Ctrl+1..5 | Blocks, Source, Arrangement, Piano roll, Mixer |
| Ctrl+Shift+4 | piano roll in a window |
| Ctrl+N / Ctrl+Shift+O | new song / open project |
| Ctrl+, | settings |

## Checks without a window

- `Ample.Stairway.exe --selftest <project folder> <out.wav>` builds the first song and writes `<out.wav>.txt` (build line, the component
  catalogue, lane levels and a timing line).
- `Ample.Stairway.exe --shot <out.png> [project folder] [block]` draws the window into a PNG and exits. It neither reads nor writes
  the person's settings. Environment variables: `AMPLE_STUDIO_SHOT_TAB` (0 to 4, the song view), `AMPLE_STUDIO_SHOT_TOOLBOX=1`,
  `AMPLE_STUDIO_SHOT_LOOP=2-3`, `AMPLE_STUDIO_SHOT_HIDE=left,right,bottom`, `AMPLE_STUDIO_SHOT_SETTINGS=1` (also writes
  `<out.png>.settings.png`) and `AMPLE_STUDIO_SHOT_ROLLWINDOW=1` (also writes `<out.png>.roll.png`).

## Sound

`install-soundfont.ps1` (next to the program in the package) downloads the General MIDI SoundFont to the folder the engine reads.

## Status

Stairway is the native Windows Studio of AMPLE and is in alpha. It has its own version line (`0.1.0-alpha.N`, then `0.1.0-beta.N`, then `0.1.0`), which the About window shows next to the
version of AMPLE it was built with. Two features are unfinished and are not part of the first releases:

- **Perform** (decks, pads and a stage for playing a set) is not in this source tree.
- **Pulse** (a play mode that plays at once and brings in what is still being built) is compiled, but nothing can switch it on: `Experimental.Enabled` is false, so there is no button, no menu item
  and no setting for it, and every way to choose a play mode keeps Fuse.

The user folder is `%LOCALAPPDATA%\ample\stairway`. It was called `studio-app`; the first start of Stairway takes that folder over once (`StudioFolder`). If it cannot (a file in use, another
Stairway using it), Stairway works in the earlier folder for that run and tries again at the next start; a copy never deletes the earlier folder.
