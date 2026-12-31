# AMPLE Serendipity (the native Windows Studio)

A native Windows (WPF, .NET 9) Studio for AMPLE. It is not part of `Ample.sln`. It builds and plays songs in its own process with the
engine and the take bank: there is no server. The plan is in `plan/native-wpf-studio.md` and the working plan in
`plan/native-studio-next.md` (state, risks, chunks, what was tested).

## Build and run

```
dotnet build src/Ample.Serendipity
src/Ample.Serendipity/bin/Debug/net9.0-windows/Ample.Serendipity.exe [project folder]
```

The tests are in `tests/Ample.Serendipity.Tests` (`dotnet test tests/Ample.Serendipity.Tests`).

## What it has

- Documents: one tab per file; songs have the views Blocks, Source, Arrangement, Piano roll and Mixer (one text, one undo history).
- Panels: Project panel, Toolbox (block types and components), Properties, Error List. They can be hidden from the View menu,
  their size and the window place are kept, and View > Reset window layout puts them back.
- Components: the Toolbox lists the components a song sees, those of the project's `.amplec` files and the built-in ones, with
  every version; adding one writes the import and `pinned@version` when needed. Instances show the template of their own version.
- Playback: build and play (F5), live rebuild, loop range (drag on the Arrangement ruler), per-lane meters in the Mixer.
- Visualiser: View > Windows > Visualiser (Ctrl+Shift+Y) opens a window of its own that draws what plays, one colour per stem. It reads the lane
  envelopes of the mixer meters (a second ahead of the play position, minus the output latency), the Fuse and Pulse block meters, the
  recent output for the spectrum and the sections of the song text; nothing is rendered again. Eleven scenes that morph into each
  other, on a beat while a song plays: radial spectrum, stem constellation, ribbon, tunnel, and five that live on a feedback
  picture (each frame draws the previous one back, zoomed, turned, rippled and faded, then the new strokes on top, at a reduced
  size and scaled up): Undertow (a waveform ring in a swirling tunnel), Prism bloom (a kaleidoscope), Mirror lake (a mirrored
  waveform and bars over ripples), Nova (starbursts and orbiting beads) and Lattice (a four-way mirrored grid). The kick zooms, the
  bass turns, the snare ripples, the high stems shift the colours apart, and the warp starts to build before a drop that the
  look-ahead sees. Arrows, 1-9, 0 and - (scenes 10 and 11) or a click change the scene, A changes them by itself at each section (and at the latest after eight
  bars), T cycles the trails choice and Shift+T switches the trails of the scene (also in the right-click menu; saved in the settings): with
  trails every shape also goes into the feedback picture and leaves ghost copies that zoom and swirl away, without them the shapes are only drawn
  on top. F11, Alt+Enter or a double click is full screen (no title, no border, the whole monitor that holds the window, the taskbar covered; it follows the window to another monitor), Esc leaves it. Picture: `AMPLE_STUDIO_SHOT_VISUALISER=<scene>[:<seconds>]`
  (and `AMPLE_STUDIO_SHOT_VISUALISER_MORPH=<scene>` for a picture halfway through the change).
  Video frames: `AMPLE_STUDIO_DEMO_VISUALISER=<folder>` with `--shot` builds the song and writes a PNG per frame
  (1280x720, 30 fps, scenes changing at each section and at the latest after three bars) plus `timeline.txt` (with the time a
  frame took); `AMPLE_STUDIO_DEMO_VISUALISER_SIZE=1920x1080` sets another size and `AMPLE_STUDIO_DEMO_VISUALISER_TRAILS=overlay` turns the trails off; ffmpeg joins the frames with the song's mp3.
- Settings: Options > Settings (Ctrl+,), the recent projects (File > Open recent) and the layout live in
  `%LOCALAPPDATA%\ample\serendipity\settings.json`. Errors of the app go to `errors.log` in the same folder.
- Gaps in the live sound: `live-gaps.log` in the same folder has a line for each block that was not there in time, with the time, what its ring held and what was asked
  (`RingGaps`), one line per block per second at most; what a ring counted before it went (a jump, Stop, another tree) is written too. Above 1 MB it begins again, and the one before is `live-gaps.old.log`.
- Memory: after a build, when nothing has played, recorded, built or been touched for 10 seconds, the Studio gives memory back to Windows (`MemoryRelief`, `AfterBuildRelief`).
  That empties the scratch pool and lets go of the takes that builds kept as input, also those of the open project; the next build reads the ones it needs again.
  Each time is a line in `memory.log` in the same folder: the sizes before and after, what was let go, and the pause.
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

- `Ample.Serendipity.exe --selftest <project folder> <out.wav>` builds the first song and writes `<out.wav>.txt` (build line, the component
  catalogue, lane levels and a timing line).
- `Ample.Serendipity.exe --shot <out.png> [project folder] [block]` draws the window into a PNG and exits. It neither reads nor writes
  the person's settings. Environment variables: `AMPLE_STUDIO_SHOT_TAB` (0 to 4, the song view), `AMPLE_STUDIO_SHOT_TOOLBOX=1`,
  `AMPLE_STUDIO_SHOT_LOOP=2-3`, `AMPLE_STUDIO_SHOT_MIXER=<mixer>` (opens that mixer; `all` shows every mixer), `AMPLE_STUDIO_SHOT_HIDE=left,right,bottom`, `AMPLE_STUDIO_SHOT_SCALE=1.25` (drawn as at 125 %), `AMPLE_STUDIO_SHOT_THEME=dark` (the theme of the picture), `AMPLE_STUDIO_SHOT_WIDTH=900` (the window width in units), `AMPLE_STUDIO_SHOT_LABELS=1` (Show labels on), `AMPLE_STUDIO_SHOT_MENU=AMPLE` (also draws that menu into `<png>.menu.png`), `AMPLE_STUDIO_SHOT_FXCOST=5` (UI-thread cost of the mode lights into `<png>.fxcost.txt`), `AMPLE_STUDIO_SHOT_SETTINGS=1` (also writes
  `<out.png>.settings.png`) and `AMPLE_STUDIO_SHOT_ROLLWINDOW=1` (also writes `<out.png>.roll.png`).

## Sound

`install-soundfont.ps1` (next to the program in the package) downloads the General MIDI SoundFont to the folder the engine reads.

## Not built yet

Floating or movable panels (no docking library yet), a piano roll as a document tab, Replace in the editor, an audio device choice,
themes, and an end to end UI test with FlaUI. See the "open" lines of `plan/native-studio-next.md`.
