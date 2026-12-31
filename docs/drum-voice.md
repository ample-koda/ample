# Drum voice

`drum-voice` makes drums from oscillators and noise, with no samples: 808 and 909 style kicks, snares, claps, hats, toms and cowbells, chiptune drums and odd ones. The classic drum machines were synthesized themselves; for other instruments AMPLE prefers samples ([samples.md](samples.md)).

```
drum-voice kit808 {
  voice kick  { preset 808-kick  pitch 110Hz..45Hz  decay 700ms }
  voice snare { preset 909-snare  noise-decay 160ms }
  voice hat   { preset 808-hat }
  pattern kick:x...x...x...x... snare:....x.......x... hat:x.x.x.x.x.x.x.x.
}
```

## Voices

Each `voice <name> { ... }` section is one drum. It starts from a `preset` and changes only what differs, so a short song stays short. A voice is written on one line or over several, with comments in between, as every section ([language/05-blocks-and-templates.md](language/05-blocks-and-templates.md)).

A sound is made of layers that are added up:

- **tone**: an oscillator whose pitch falls from a start to an end pitch (the boom of a kick, the body of a snare or a tom);
- **noise**: white or pink noise through a filter, with its own decay (the rattle of a snare, a hat, a clap; a clap starts it again a few times);
- **click**: a very short transient for the attack;
- **modes**: more tones at a multiple of the pitch of the tone (the parts of a membrane, a bell);
- **metal**: detuned squares through a high-pass and a band-pass (hats and cymbals);
- **amp**: attack and decay of the whole sound, then drive and level.

The layers are the voice engine of AMPLE (its oscillators, filters and envelopes), so a drum voice is exact and the same on every machine: the noise is seeded by the block, and the same text gives the same take.

### Presets

`808-kick`, `808-snare`, `808-clap`, `808-hat`, `808-open-hat`, `808-tom`, `808-cowbell`, `808-rim`, `909-kick`, `909-snare`, `909-clap`, `909-hat`, `909-open-hat`, `chip-kick`, `chip-snare`, `chip-hat`, `long-kick`, `noise-snare`, `pedal-hat`, `china`, `rimshot`, `cross-stick`, `ride-bow`, `ride-bell`, `crash`.

`long-kick` falls for two seconds; `noise-snare` is pure noise. `pedal-hat` is the short chick of a hat closed by the foot, `china` a trashy cymbal,
`rimshot` and `cross-stick` the two rim strokes of a snare, `ride-bow` and `ride-bell` the two places a ride is played, `crash` a crash whose metal blooms
over the first 45 ms after a short splash.

### Level and the ceiling of a voice

`level` is the level of the voice in dB, -60 to 12. It is not added to the level of the preset: a written `level` takes its place. Most presets have 0 dB;
these have a level of their own:

| Preset | Level |
|---|---|
| `808-kick` | -1 dB |
| `808-clap`, `909-clap` | 9 dB |
| `noise-snare` | 12 dB |
| `pedal-hat` | 4 dB |
| `ride-bow` | 3 dB |
| `ride-bell` | -4 dB |
| `crash` | 6 dB |

So `level 0 dB` on `909-clap` is 9 dB softer than the preset, and `level -1 dB` on `ride-bow` is 4 dB softer.

A voice is clipped at full scale before the hits are added up. Below that ceiling `level` is an exact gain: 6 dB less is 6 dB less. `909-kick` and
`909-clap` reach the ceiling at their own level, so more level distorts them and adds little loudness (measured: `909-kick` with `level 6 dB` is 2.2 LU
louder, `909-clap` with `level 12 dB` has the peak of the preset). To make such a voice louder in the mix, lower the other voices or raise the level
behind the block.

In a pattern `X` is a hit about 2 dB louder than `x`, and `o` one about 5.4 dB softer. On a voice at the ceiling `X` changes little.

### Options of a voice

| Option | Value | What it does |
| --- | --- | --- |
| `preset` | `808-kick`, `808-snare`, `808-clap`, `808-hat`, `808-open-hat`, `808-tom`, `808-cowbell`, `808-rim`, `909-kick`, `909-snare`, `909-clap`, `909-hat`, `909-open-hat`, `chip-kick`, `chip-snare`, `chip-hat`, `long-kick`, `noise-snare`, `pedal-hat`, `china`, `rimshot`, `cross-stick`, `ride-bow`, `ride-bell`, `crash` | The sound the voice starts from; the other options change what differs. |
| `wave` | `sine`, `triangle`, `square` | The wave of the tone. |
| `tone` | % | The level of the tone, 0 to 100 % (0: no tone). |
| `pitch` | text | The pitch of the tone: a start and an end (120Hz..48Hz) or one pitch (560Hz). |
| `pitch-decay` | ms | How fast the pitch falls. |
| `tone-decay` | ms | How long the tone lasts. |
| `noise` | % | The level of the noise, 0 to 100 % (0: no noise). |
| `noise-color` | `white`, `pink` | The noise. |
| `noise-filter` | `lowpass`, `highpass`, `bandpass` | The filter of the noise. |
| `cutoff` | Hz | The cutoff of the noise filter (Hz or kHz), or a start and an end (2200Hz..190Hz): the cutoff then moves from the start to the end. |
| `cutoff-decay` | ms | How fast the cutoff moves from its start to its end. |
| `resonance` | % | The resonance of the noise filter, 0 to 100 % (a band-pass of Q 20 is about 98.5 %). |
| `noise-decay` | ms | How long the noise lasts. |
| `click` | % | The level of the click, 0 to 100 % (0: no click). |
| `click-length` | ms | How long the click lasts. |
| `attack` | ms | The attack of the whole sound. |
| `decay` | ms | The decay of the whole sound. |
| `drive` | % | Saturation of the whole sound, 0 to 100 %. |
| `level` | dB | The level of the voice; it replaces the level of the preset (`909-clap` has 9 dB). |
| `gain` | dB | A gain on top of the level: 3 dB plays the voice 3 dB louder than its preset or its level says. -60 to 24. |
| `bursts` | number | How often the noise starts again (a clap: 3 or 4), 1 to 8. |
| `spread` | ms | The time between the bursts. |

### Modes

`mode N { ... }` inside a voice, N from 1 to 6. Each mode is a sine at a multiple of the pitch of the voice and follows its pitch drop. A mode of a preset is changed by the mode with the same number.

| Option | Value | What it does |
| --- | --- | --- |
| `ratio` | number | The frequency as a multiple of the pitch, 0.1 to 16. |
| `level` | % | The level, 0 to 100 %. |
| `decay` | ms | How long the mode lasts; 0 leaves the end to the `decay` of the voice. |

```
voice tom { pitch 89Hz..85Hz  pitch-decay 50ms  mode 2 { ratio 1.59  level 50 %  decay 1760ms }  mode 3 { ratio 2.14  level 28 %  decay 990ms } }
```

### Metal

`metal { ... }` inside a voice: up to 8 squares at `base` times each ratio, added up and sent through a high-pass and a band-pass.

| Option | Value | What it does |
| --- | --- | --- |
| `base` | Hz | The frequency the ratios multiply, 20 to 20000 Hz. |
| `ratios` | text | 1 to 8 numbers in quotes, 0.1 to 64. Default: `"1 1.483 1.8 2.546 2.63 3.897"`, the classic six. |
| `level` | % | The level, 0 to 100 % (0: no metal). |
| `attack` | ms | The attack. |
| `decay` | ms | How long the metal lasts; 0 leaves the end to the `decay` of the voice. |
| `highpass` | Hz | The cutoff of the high-pass (0: none). |
| `highpass-resonance` | % | Its resonance, 0 to 100 %. |
| `bandpass` | Hz | The centre of the band-pass (0: none). |
| `bandpass-resonance` | % | Its resonance, 0 to 100 %: a narrower band. |
| `punch` | % | An extra level at the start, 0 to 500 % (100 %: twice as loud). |
| `punch-decay` | ms | How fast the extra level falls. |

The amp envelope (`decay` of the voice) multiplies every layer, so a long cymbal uses `decay 0ms` in the metal and a long `decay` in the voice.

An option the voice does not have, or a word a choice does not take (`preset 808-kik`), is AMP1125.

## The pattern

The pattern is written exactly as in `drums` ([samples.md](samples.md)): a lane per voice, its name and its steps, with strength, chance (`x?30%`), flam, roll (`r3`, `r3-10`), nudge and longer hits. `patterns`, `song`, `swing`, `humanize`, `nudge`, `choke` and `seed` work as there. Every lane must be one of the block's voices: its own sections, or a voice of the kit it starts from (AMP2109).

## Playing it on the keys

In Studio every key of the keyboard and every pad plays a voice of the block, and the name of the voice stands on the key.

- The `map` line and the General MIDI drum numbers come first: `kick` is on 36, `snare` on 38.
- A voice with a name of its own (`tick`) gets the first free key from 36 up.
- The keys that are left play the voices again, from the C of 60 on.
- A block with every General MIDI voice has no free key: the panel names the voices without one, and a `map` line gives them a key.

A song that is built knows only the `map` and the General MIDI numbers. A take that is kept writes the keys it used into the `map`, for example `map "37=tick"`, so it stays the same when the
block gets more voices. From ample 4 on the build names the notes that no voice plays (AMP5355).

## A .ampledrum file

The voices of the drums block kits `ample-circuit`, `808`, `909` and `chip` are voices of this block (see Built-in drum kits in samples.md); a drums block plays them with `kit ample-circuit`.

### Louder than full scale

From `ample 4` a voice louder than full scale keeps its peaks up to the output of its block, as every other block does: `gain 6 dB` on a `909-kick` is 6 dB
louder and sounds the same. In a song with float takes (the default) the peaks stay in the take, and a mixer or a limiter after the block brings them down; a
take of 16 bits still ends at full scale. In `ample 1` to `3` every voice was cut at full scale before anything was added up, so more level only made the kick
square. Migrating writes `voice-peaks ample-legacy-v0.3.2` into a block with synthesized voices, so it sounds as it did; take the line out for the new sound.
The `drive` of a voice is a part of its sound and works in both. A lane of a drums block with `source synth:<synth block>` is not such a voice: that sound is
still cut at full scale before it is added, in every version.

### The 909 in balance

From `ample 4` `kit 909` without a name plays `909 balanced`: the voices of the 909 at levels that make a beat without a mixer. `kit 909 modern` is the 909 of
`ample 2` and `3`, and an older song keeps it: migrating writes the name wherever the song names the kit (`kit`, `fallback`, `map` and the `source` of a voice).
Measured per voice, alone, a hit on every beat at 120 BPM (BS.1770 K-weighting, relative to the kick of the same kit):

| Voice | `909 modern` | `909 balanced` |
| --- | --- | --- |
| kick | 0 LU | 0 LU |
| snare | -8.4 LU | -5.9 LU |
| clap | -10.5 LU | -6.0 LU |
| tom, lowtom, hightom | -5.8 to -6.2 LU | -5.8 to -6.2 LU |
| rim | -15.9 LU | -9.9 LU |
| hat | -17.0 LU | -10.0 LU |
| open | -9.2 LU | -9.7 LU |
| crash | -1.5 LU | -8.0 LU |
| ride | -10.2 LU | -9.7 LU |

A drum-voice block that starts from a built-in kit plays at the level of that kit, as a drums block does. A lane with `source synth:<synth block>` gets no kit level.

The voices can live in a file, so several songs share one kit: `file drums/808.ampledrum`. The file holds voice sections as the song writes them. A voice in the song wins over one of the same name in the file.

- `ample drum-voice extract song.amplet kit808` writes the voices of the block to a new file (`drums/kit808.ampledrum`, or `-2`, `-3` ... when that name is taken; never over an existing file) and lets the block read it.
- `ample drum-voice embed song.amplet kit808` copies the voices of the file back into the block in place of its `file` line; the file stays.
- Extract followed by embed gives the same song text. The voices must stand together in the block (only comments and blank lines between them).
- The file is read as untrusted input: it must be inside the project, at most 256 KB, at most 256 voices, and hold only voice sections. A change of the file makes a new take.
