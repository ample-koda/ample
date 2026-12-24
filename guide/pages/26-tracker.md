---
title: Tracker music
summary: Play an old module, change it row by row, and mix it with the rest of your song.
---

# Tracker music

A [tracker](glossary#tracker) shows music as a list of rows that runs from top to bottom. A row is a moment, a column is a voice. In a cell you write a note, the number of an instrument, a volume and an effect. Much of the music of the demo scene and of nineties games was made this way, and it is still shared as [modules](glossary#module): small files that hold the notes and the samples together.

AMPLE plays such a file, lets you change it, and gives you its voices as sounds in your own mix.

## Bring a module in

Drop a `.mod`, `.s3m`, `.xm`, `.it` or `.mptm` file on your song. AMPLE looks into the file and shows its title, its length and its voices, and asks what you want.

- **Play the original**: a `tracker` block that plays the file as it is.
- **Make it editable**: the music becomes text and the samples become WAV files, so everything can be changed.
- **Turn it into AMPLE tracks**: every instrument becomes a clip with a sampler. Some tracker effects do not survive this; the window lists them first.
- **Inspect only**: look and listen, and leave your song as it was.

> **Tip** Start with *Play the original*. When you change the first note later, AMPLE asks and makes the editable copy then. Your file is never changed.

A block that plays a module looks like this:

```
tracker original {
  file trackers/original.it
  lanes lane1=1+2 lane2=3..6 lane3=rest
}
```

## Write a pattern

Double click the block to open the editor. The [pattern](glossary#pattern) fills the middle, with one column for each [channel](glossary#channel). The list of **orders** says which pattern plays when.

1. Click a cell and press **Record** (**Ctrl+Space**).
2. Play notes on your keyboard. The keys `Z` to `M` are one octave, with the black notes on the row above; `Q` to `U` are the octave above it.
3. Each note goes into the row and the cursor jumps down by the edit step.
4. Press **F7** to hear the pattern from the cursor on, **F8** to stop.

> **Note** If your fingers know another tracker, choose its keys in the settings of the editor: OpenMPT, FastTracker 2 or Impulse Tracker.

In the text, the same pattern is a list of the rows that hold something:

```
pattern 0 "A" rows 16 {
   0  1 C-4 01 v40 | 2 C-2 02
   4  1 E-4 01 v40
   8  1 G-4 01 v40 | 2 G-2 02
  12  1 C-5 01 v32
}
```

Row 4 has one note, in channel 1: E of octave 4, instrument 1, volume 40. Change it in the text or in the editor; it is the same thing.

## Let a formula write the notes

You can fill a channel with a note expression, just as in a clip:

```
fill pattern 0 channel 1 rows 0..15 instrument 1 = "c4:1/4 e4:1/4 g4:1/4 c5:1/4"
```

The notes play at once. A cell you write yourself wins over the formula. **Bake** turns the formula into plain cells when you want to edit every one of them.

## Mix it

A module is one sound until you give it [lanes](glossary#lane). `lane1=1+2` puts channels 1 and 2 on an output of their own, `lane3=rest` everything that is left. Each lane then goes to its own effect or its own place in a [mixer](glossary#mixer).

> **Careful** Send the lanes to the mixer, or the whole block, not both. Otherwise you hear those voices twice; AMPLE warns you when that happens.

You can go further:

- Take the notes out with `notes` and let a synth play them.
- Send a clip in, and the instruments of the module play your notes.
- Give a channel a volume that changes over the bars, as with any other block.

## Save it as a module

**Export** writes a module that other trackers can open. The formats do not all hold the same things: a `.mod` has 31 samples and four classic columns, an `.it` has much more. AMPLE shows what would be lost before it writes anything.

> **Try it** Open the demo *Signal Lamp*. Open the tracker, find the pattern where a bar has seven eighths, and mute channels one at a time to hear what each one does.

Next: back to [Float takes](float-takes), or to [the sequencer](sequencer), the other way to build with patterns.
