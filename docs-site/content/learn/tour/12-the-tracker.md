---
title: The tracker
order: 75
lead: Play a module from the days of ProTracker and Impulse Tracker, change it row by row, and mix its channels like any other sound.
---
A `tracker` block plays tracker music: patterns of rows, one column for every channel, with samples or the FM sounds of an old sound card. It reads `.mod`, `.s3m`, `.xm`, `.it` and `.mptm` files, and it reads the same music written as text, in a file that ends in `.ampletracker` or in the song itself.

{{shot tracker-editor | The tracker editor on a song with eight channels | The orders on the left, the pattern in the middle, and the panels for instruments, samples and the song on the right.}}

## Bring a module in

Drop the file on your song. AMPLE shows what is in it and asks what you want:

- **Play the original** plays the file as it is.
- **Make it editable** writes the music as text and the samples as WAV files.
- **Turn it into AMPLE tracks** makes a clip and a sampler for every instrument.
- **Inspect only** changes nothing.

When the module has a tempo of its own, you can give that tempo to the song, or let the module keep its own clock.

{{shot tracker-import | The import window | What is in the module, what you want to do with it, and a list of everything that the choice would lose.}}

## Write in the grid

Press **Record** and play: `Z` to `M` is one octave of the computer keyboard, `Q` to `U` the next. A MIDI keyboard works too. If your hands know OpenMPT, FastTracker 2 or Impulse Tracker, choose its keys in the settings of the editor. Every change is a change of the text of your song, so Ctrl+Z, the history and the source view work as always. A pattern line looks like this:

```
pattern 0 "A" rows 16 {
   0  1 C-4 01 v40 | 2 C-2 02
   4  1 E-4 01 v40
}
```

A channel can also be filled by a note expression with a `fill` line, and baked to plain cells later.

## Put it in your mix

`lanes lane1=1+2 lane2=ins:4 lane3=rest` gives channels or instruments an output of their own. So the bass of a module can go through a compressor that listens to its drums, and the lead can go to a reverb. The `notes` output lets a synth of AMPLE play the notes of the module, and the `notes` input lets the instruments of the module play yours. A channel takes a curve for its volume, pan, pitch and filter.

## Save it again

**Export** writes a module for another tracker. Each format holds other things, so you see a list of what would be lost before anything is written. A module that you only played can always be exported byte for byte as it came in.

The [tracker page of the reference](https://github.com/ample-koda/ample/blob/main/docs/tracker.md) has every key, every effect and what the tracker cannot do.

{{ample Related | /learn/ample/tour/the-sequencer-and-jam=The sequencer and AMPLE Jam, /learn/ample/tour/keys-mixer-and-windows=Keys and shortcuts}}
