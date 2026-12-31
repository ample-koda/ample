# Compressor 2.0

> A `compressor` without sections is the 1.x compressor and sounds as before.

```
compressor glue {
  threshold -22 dB
  ratio 3
  attack 12 ms
  release 160 ms
  makeup 2 dB
  curve { type smooth }
  detector { mode rms  window 20 ms  link 80 % }
  time { hold 20 ms  auto-release on }
  output { mix 70 %  auto-gain off }
  from drums.audio -> audio
}
```

`threshold`, `ratio`, `attack`, `release`, `makeup`, `keyFilter` and `channels` stay options of the block. With sections their ranges are wider: ratio 0.4 to 30
(below 1 raises what is over the threshold), attack 0 to 500 ms, release 1 to 4000 ms, makeup -30 to 30 dB. A value outside the 1.x range without sections is an error.

## Sections

| Section | Option | Values | Meaning |
| --- | --- | --- | --- |
| `curve` | `type` | clean, smooth, vintage, soft | Knee 0, 6, 7 and 15 dB. vintage: the reduction levels off towards 24 dB. |
| | `knee` | `type` or 0 to 24 dB | Knee width; `type` takes the width of the type. |
| | `range` | 0 to 60 dB | Most the level is moved (0: no limit). |
| `detector` | `mode` | peak, rms | What the level is. |
| | `window` | 1 to 500 ms | Averaging time of rms. |
| | `link` | 0 to 100 % | 100: one gain for both channels, 0: two compressors. |
| | `stereo` | left-right, mid-side | Detect and compress the channels or the middle and the side. |
| | `lookahead` | 0 to 20 ms | The detector looks ahead of the sound; no delay is added. |
| `time` | `hold` | 0 to 1000 ms | The gain stays down this long before release. |
| | `auto-release` | off, on | Short peaks let go quickly, long compression slowly; `release` is the longest time. |
| `key` | `low-cut`, `high-cut` | Hz | The detector hears only this band. Works with and without a key input. |
| | `listen` | off, on | The output is the sound the detector hears. |
| `output` | `mix` | percent or a curve | Compressed sound against the sound itself (parallel). |
| | `auto-gain` | off, on | Adds the reduction a full-scale peak gets. |

`threshold`, `ratio`, `attack`, `release` and `makeup` take a curve (`auto`, `lfo`, `env`). The key input and `keyFilter` work as before; `keyFilter` is a low-cut of the key input only.

## Mode nectar and the 1.x options

Three options of the block itself (not sections) work with and without sections:

| Option | Values | What it does |
|---|---|---|
| `mode` | standard, nectar | nectar: a measured compressor law (below). |
| `reduction` | linear, db | 1.x only. linear lowers the part over the threshold in amplitude; db lowers it in dB by the ratio. |
| `knee` | 0 to 24 dB | 1.x only. Width of a soft knee around the threshold; works with `reduction db`. With `mode nectar` a written knee replaces the 5.5 dB (`knee 0 dB` is a hard corner). |

`reduction db` is the law of most compressors: with `ratio 4`, 4 dB over the threshold comes out as 1 dB over. `reduction linear` (the default without
sections) divides the amplitude over the threshold by the ratio, which reduces less. A steady sine with a peak of -9.1 dBFS, `threshold -24 dB`,
`ratio 4`, `attack 5 ms`, `release 120 ms`:

| | Peak out | Reduction |
|---|---|---|
| `reduction db` | -19.8 dBFS (the law says -20.3; the rest is the ripple of the release) | 10.6 dB |
| `reduction linear` | -17.2 dBFS | 8.0 dB |

`makeup 6 dB` adds exactly 6 dB to both. A peak shorter than the attack passes: drums through `attack 5 ms` lose loudness and keep most of their peak.

`mode nectar` is one measured law in both versions:

- the level is the power of the sound (the mean of the channels), followed with a time constant of 0.4 ms;
- the threshold is read 1.25 dB lower, the knee is 5.5 dB wide (quadratic) unless a knee is written, and the reduction is in dB by the ratio;
- the gain itself is smoothed: `attack` moves it down (by 1 - e^(-1.95 / attack) per sample), `release` brings it 90 % back in the written time;
- the channels share one gain, and there is no look-ahead.

`threshold`, `ratio`, `attack`, `release`, `makeup` and the knee still set the law, as with `mode standard`. With sections, `curve { knee }`, `key` and `output` work; `curve { type range }`, the `detector` section and the `time` section (hold, auto-release) are errors, because the law fixes its own detector and timing, and a ratio under 1 is an error.

The 1.x compressor has no `detector` option: an RMS level is `mode nectar`, any other detector is `detector { mode ... }` of version 2.0 (AMP2266, with a quick fix for the cases that map).

## Reduction output

A compressor with sections has a second output, `reduction`: a `control<dB>` with 1000 values per second. Each value is the largest reduction (of the channels) in that millisecond, in thousandths of a dB: positive when the sound is turned down, negative when it is turned up (ratio below 1), 0 where nothing happens or the block is `enabled off`. It is the reduction of the compressed sound; `makeup`, `auto-gain` and `mix` are not in it.

```
volume pump {
  from keys.audio -> audio
  from bus.reduction -> gain
}
```

A compressor without sections has no `reduction` output.

Example: `docs/examples/compressor-2/song.amplet`.
