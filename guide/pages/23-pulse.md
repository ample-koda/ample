---
title: Pulse and its modes
summary: Play a song without building it first, and choose how close to the built sound it has to be.
---

# Pulse and its modes

With **Build and play**, AMPLE makes the sound first and then plays it. **Pulse** starts playing without building the whole song first. Its four modes decide what you hear while the exact sound is not there yet. They never change what **Build** makes.

> **Note** Pulse is still experimental. It is in Serendipity, the AMPLE desktop app, and not in AMPLE in the browser. It has been tried on Windows only; other systems are not tested.

To use it, choose **Pulse** next to **Build** and **Fuse** in the header, or under **Play**, then **Play mode**, and play the song. The song needs a `master` block. The status bar shows an icon for the mode the active song will use; click the icon to read what that mode does.

## Which mode to choose

| You want to | Mode | What you give up |
|---|---|---|
| Turn knobs and change notes while the song plays | `jam` (the default) | It can sound a little different from Build |
| Hear what Build would make | `exact` | You may wait, and a heavy song can stutter |
| Start soon and end up with Build's sound | `dynamic` | The first part is a rough version |
| Start soon and do not mind a rough version | `quick` | It stays rough and is not compared with Build |

Start with `jam` while you write. Switch to `exact` or `dynamic` when you want to judge the sound, and use **Build** for the final word.

Live knobs and notes work in `jam` only. In the other three modes, a change is heard the next time you play, and playing starts at the beginning of the song.

## Say it in the song or in the project

A song says it with one `settings` line in its AMPLE code:

```
settings { pulse.mode dynamic }
```

Several settings go on the same line:

```
settings { pulse.mode dynamic pulse.lead 2 pulse.tail 8 pulse.keep on }
```

For a whole project, open **Tools**, then **Project settings**, and open **Advanced** at the bottom (it is closed at first). The Pulse settings there have plain names and are the defaults for every song in the project. They are saved in `.ample/project.json`, with the same names without `pulse.`:

```
"settings": {
  "pulse": { "mode": "dynamic", "lead": "2" }
}
```

This is only the Pulse part of that file. The window is the safer way to change it.

A song goes before its project, one setting at a time. A project that says `dynamic` with a lead of 2, and a song that says `pulse.mode quick`, give that song `quick` with a lead of 2.

## The settings

| Setting | Values | Default | Used in |
|---|---|---|---|
| `pulse.mode` | `jam`, `exact`, `dynamic`, `quick` | `jam` | |
| `pulse.reverb` | `direct`, `delayed` | `direct` | `jam` |
| `pulse.come-in` | `bar`, `direct`, `fade` | `bar` | `jam` |
| `pulse.lead` | 0 to 16 bars | 1 | `dynamic`, `quick` |
| `pulse.tail` | 0 to 16 bars | 4 | `dynamic`, `quick` |
| `pulse.buffer` | milliseconds, 0 to 10000 | 1500 | `exact`, `dynamic`, `quick` |
| `pulse.parallel` | `on`, `off`, a number of threads | on in `exact` and `quick`, off in `dynamic` | `exact`, `dynamic`, `quick` |
| `pulse.keep` | `on`, `off` | `off` | `exact`, `dynamic`, `quick` |

The project says how many threads `on` means (`threads`, empty: the physical cores) and the most that may render the blocks of a song (`threads-max`, empty: the logical processors). That maximum also holds for a song that says nothing; a song that asks for more gets the maximum, with a warning in the log. It is not a limit on all of Pulse: two workers are always there, and the rough version of `dynamic` and `quick` uses at least two threads.

The project also says how much disk space each of the two Pulse segment caches (16-bit and float, under `.ample`) may take: `cache`, in MiB, 256 to 1048576, default 4096 (4 GiB). Only a project says it, not a song. The caches are only written with `pulse.keep on`.

### Long reverbs: pulse.reverb

```
settings { pulse.mode jam pulse.reverb delayed }
```

With `direct`, a long reverb is there from the start. It differs slightly from Build, and a big song starts a few seconds later. With `delayed`, the song starts soonest and the reverb joins once it has been built.

### Late parts: pulse.come-in

```
settings { pulse.come-in fade }
```

A part that is not ready when the music starts (after Play, a jump or a change) is silent until it is, then joins. With `bar` it joins on the next bar line. With `direct` it joins at once; a note can come in without its attack, and with a click. With `fade` it joins at once, faded in over 15 ms. Build does not use it.

### Run-up: pulse.lead and pulse.tail

```
settings { pulse.mode quick pulse.lead 4 pulse.tail 8 }
```

An effect or instrument depends on what came before. `pulse.lead` says how many bars are played in, unheard, before the place you start from. `pulse.tail` says how many bars before that an echo or reverb may begin, so it is already ringing when you arrive. More bars can bring the rough version closer to Build, and take longer to work out.

### Keeping the exact sound: pulse.keep

```
settings { pulse.mode dynamic pulse.keep on }
```

With `on`, AMPLE works out the exact sound of the whole song after playback stops and keeps it for next time. That takes processor time and disk space.

## What happens when you play

In `jam`, the blocks that can run live do so. A block that needs a built take, and has none yet, is silent and marked RENDER. It is built in the background and comes in on a bar line.

In the other modes, AMPLE first makes the notes and curves of the song; the status bar says it is opening.

- `exact` plays only sound that equals Build's. Where that is not ready, you hear silence. On a heavy song the wait can be long, and playback can stutter. There is no window that shows how long it will take.
- `dynamic` plays a rough version when the exact sound is not ready, and changes over to the exact sound at a bar line once it is.
- `quick` plays the rough version all the way.

The first play usually has the most to work out. The same applies when playback goes on from another place in the song: `exact` is silent until the sound for that place is ready, and `dynamic` and `quick` start roughly again, with the run-up of `pulse.lead` and `pulse.tail`.

Treat what `dynamic` plays as an approximation until it has been checked. The log says when a rough start happened. For parts it has compared, it says whether they were equal to Build or which blocks differed. Not every part is necessarily compared. `quick` is never compared.

A block that cannot be played this way is named in the log.

These modes store working files in the project, under `.ample/pulse-state`. They can grow to several gigabytes.

## The sample check

`exact`, `dynamic` and `quick` reuse sound that was worked out before. So AMPLE checks that your sample files still hold what they held, or you could hear an old sound. `jam` does not need this check.

The check starts in the background when you go to a song that uses one of those three modes. If it takes more than a few seconds, or you play before it is done, a window called **Checking samples** appears with these choices:

- **Wait**: every file is checked by its content. The window closes when the check is done.
- **Size and date only (low risk)**: only files with another size or date are read again. A sample replaced by one with the same size and date is not noticed.
- **Close project**: stops checking and closes the project.

The choice is remembered for the project, on this computer only. Change it in **Project settings**, under **Check samples when a song opens** (**Check everything** or **Size and date only**). While less is checked, an icon in the status bar says so and offers **Check now**.

Next: back to [Build, play and stop](build-play-stop), which makes the sound you can rely on.
