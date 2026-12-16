---
title: Pulse settings
order: 90
lead: Pulse starts playing before the song is built. Its settings decide what you hear until the exact sound is there.
---
## What Pulse does

With Build and play, AMPLE makes the sound first and then plays it. Pulse starts playing without building the whole song first. Its four modes decide what you hear while the exact sound is not there yet. They never change what Build makes.

Pulse is experimental. A standard release of the Studio has no Pulse button. It has been tried on Windows only. To use it, switch on Fuse in the header, then Pulse, and play the song. The song needs a master block.

{{shot studio-native-neon | The Pulse button in the Studio | The header of the Studio (neon theme): Build, Fuse and Pulse next to the transport.}}

## The modes

| You want to | Mode | What you give up |
|---|---|---|
| Turn knobs and change notes while the song plays | `jam` (default) | It can sound a little different from Build |
| Hear what Build would make | `exact` | You may wait, and a heavy song can stutter |
| Start soon and end up with Build's sound | `dynamic` | The first part is a rough version |
| Start soon and do not mind a rough version | `quick` | It stays rough and is not compared with Build |

Live knobs and notes work in `jam` only. In the other three modes a change is heard the next time you play, and playing starts at the beginning of the song.

## In the song

One settings line in the song, several settings on the same line:

{{amplet A song with Pulse settings}}
composition "Pulse settings" { ample 3  tempo 100  master-seed 20261017 }

settings { pulse.mode dynamic pulse.lead 2 pulse.tail 4 pulse.keep on }

midi-clip chords {
  notes "1:0:2:48:80 1:0:2:55:75 1:0:2:64:90 1:2:2:53:80 1:2:2:57:75 1:2:2:65:90"
  bars 1
}

mda-piano keys {
  from chords.notes -> notes
  gain -6 dB
}

reverb room {
  from keys.audio -> audio
}

master output {
  from room.audio -> audio
}
{{/amplet}}

For a whole project, Tools, Project settings has the same rows as defaults for every song. They are saved in `.ample/project.json` under `settings`, with the same names without `pulse.`. A song goes before its project, one setting at a time.

## Every setting

| Setting | Values | Default | Used in |
|---|---|---|---|
| `pulse.mode` | jam, exact, dynamic, quick | jam | all |
| `pulse.reverb` | direct, delayed | direct | jam |
| `pulse.lead` | 0 to 16 bars | 1 | dynamic, quick |
| `pulse.tail` | 0 to 16 bars | 4 | dynamic, quick |
| `pulse.buffer` | milliseconds, 0 to 10000 | 1500 | exact, dynamic, quick |
| `pulse.parallel` | on, off, a number of threads | on in exact, off in dynamic and quick | exact, dynamic, quick |
| `pulse.keep` | on, off | off | exact, dynamic, quick |

## What each costs

- `pulse.reverb`: with `direct` a long reverb is there from the start; it differs slightly from Build, and a big song starts a few seconds later. With `delayed` the song starts soonest and the reverb joins once it is built.
- `pulse.lead`: bars played in, unheard, before the place you start from. `pulse.tail`: bars before that where an echo or reverb may begin. More bars bring the rough version closer to Build and take longer to work out.
- `pulse.buffer`: the sound that must be ready ahead of the play position before playing starts. A larger buffer lowers the risk of stutter and delays the start.
- `pulse.parallel`: more threads build faster and use more of the processor. The project says what `on` means (`threads`, empty: the physical cores) and the most a song may ask for (`threads-max`, empty: the logical processors). A song that asks for more gets the maximum, with a warning in the log.
- `pulse.keep`: after playback stops AMPLE works out the exact sound of the whole song and keeps it for next time. That takes processor time and disk space.

## pulse.cache

`pulse.cache` is a project setting, not a song setting. It limits the disk space of each of the two segment caches (16-bit and float), in MiB, 256 to 1048576, default 4096 (4 GiB). The caches are only written with `pulse.keep on`. Working files of the modes are stored under `.ample/pulse-state` in the project and can grow to several gigabytes.

## The sample check

`exact`, `dynamic` and `quick` reuse sound that was worked out before, so AMPLE checks that the sample files still hold what they held. The check starts in the background when you go to a song that uses one of those modes. If it takes more than a few seconds, a window called Checking samples offers: Wait (every file is checked by its content), Size and date only (low risk: a sample replaced by one with the same size and date is not noticed), or Close project. The choice is remembered for the project, on this computer only.

{{ample Related | /learn/ample/language/float-takes=Float takes, /learn/ample/language/plugins=Plugins}}
