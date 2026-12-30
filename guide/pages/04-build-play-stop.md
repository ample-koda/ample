---
title: Build, play and stop
summary: What the buttons in the header do, and what to do when a build fails.
---

# Build, play and stop

Three things happen in AMPLE, and they have their own buttons: making the sound (**build**), listening to it (**play**) and stopping.

![[shot:transport-header|The header: Build, the progress bar, Play, Stop and Loop.]]

## Build

**Build** makes the sound of every block that is **out of date**. A block is out of date when something it depends on has changed since it was last built: its own settings, a sample it reads, or a block that feeds it. Blocks that are not out of date are not made again, so changing the tempo of one block does not rebuild the whole song.

While it builds, the bar shows how far it is and which blocks are busy. Build does not play anything, and it also builds changes that you have not saved yet.

## Play

**Play** plays the song. If everything is built, it just plays. If something is out of date, the button says **Build and play**, builds what is missing and then plays. Hover over it to see which blocks were out of date.

The small label next to it tells you what you are hearing: the song, a block, or a file from the project. **Loop** repeats the sound when it ends; if you chose some bars in the Arrangement, a "Play bars" button plays only those.

### Play lights

While the song plays, the Blocks view lights up: the blocks you can hear glow in neon and the lines between them carry the signal, from output to input. The look of a block shows what it does: drums hit with the beat, a bass swells, notes flicker, a filter sweeps, a delay or a reverb sends out rings, a compressor squashes, a mixer merges and the master glows. A block that is quiet for a moment dims, and a louder block glows harder; the playhead in the waveform of each lit block runs along with the song at the place its own take holds. The lights show only while what you hear is the song as it is now: edit a block and they go out. The **Lights** button next to **Map** switches them off and on.

### The Visualiser

Serendipity (the desktop app) can show the song as moving light in a window of its own: **View > Windows > Visualiser**, or Ctrl+Shift+Y. It follows whatever plays and uses the sound of each stem (the sounds that go into the mixer), so every stem has its own colour from the theme. Because the song is already built, it also looks about a second ahead: a ring closes in just before a hit, small lights fly in and arrive exactly when you hear the note, a glow swells before a big moment, and the colour of the next section comes in during the last beat before it. When only live sound is available (Pulse without built takes) it reacts to the sound as it comes, without looking ahead.

The arrow keys or a click change the scene (a radial spectrum, a stem constellation, a ribbon and a tunnel); one scene flows into the next, and while a song plays the change lands on a beat. A turns on the automatic change at the start of each section. F11 or a double click make the window full screen, and Esc brings it back.

There is also an experimental way to play without building the whole song first, described in [Pulse and its modes](pulse). It is in Serendipity (the desktop app), not in AMPLE in the browser.

### The bar on top

The bar on top has the buttons to play the song and to set its tempo.

- **Tempo**: drag the number up or down, or double-click it to type. The song changes when you let go. A song with later tempos shows its first tempo; while it plays, the box shows the tempo of the bar you hear.
- **Metronome**: clicks on every beat. The clicks are not exported.
- **Where it starts**: click the ruler while the song stands still, and the next Play starts there. Stop goes back to that bar; Stop again goes to bar 1.
- **Pattern** or **Song** (in the Nectar workflow): Pattern repeats only the chosen pattern. **Live** plays without a build. **Exact** builds the song first and sounds like the export.

## Stop

There is one **Stop** button. While a build is running it says **Cancel build** and cancels it: the blocks that were already finished are kept. Otherwise it stops the sound.

| What | Keys |
|---|---|
| Play or stop | Space |
| Build | Ctrl+B |

## When a build fails

Sometimes a block cannot be made, for example because a file it needs is missing. Then:

1. The header shows a red badge such as **1 failed**.
2. The **Log** tab lists the problem with its code, in red.
3. A click on that line opens the **Source** view, and the line the problem belongs to is underlined in red.

![[shot:build-failed-log|The build log after a failed build. The red line leads to the code; "Show block" leads to the block in the node editor.]]

![[shot:build-failed-code|The red line in the Source view. Hover over it to read the full message and copy it.]]

Hover over the underlined line: a card shows the message in text that you can select, with a button to copy it. Fix the problem, and as soon as you change that line the red mark goes away. It comes back at the next build only if the problem is still there.

> **Tip** The **Show block** button on a log line goes to the block in the node editor instead of the text.

## Seeds, in short

Some blocks make small "random" choices, such as how hard each drum hit is. Those choices come from a **seed**. As long as the seed stays the same, a build gives exactly the same sound. The number on the project line, the **master seed**, gives every block its own seed unless the block has one of its own.

Next: how to keep your work safe and try things out in [Versions](versions).
