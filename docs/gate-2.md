# Gate 2.0

> A `gate` without sections is the 1.x gate and sounds as before.

```
gate tight {
  threshold -32 dB
  attack 2 ms
  hold 25 ms
  release 120 ms
  curve { ratio 6  knee 6 dB  range 30 dB  hysteresis 18 dB }
  detector { mode peak  window 15 ms  lookahead 6 ms }
  key { low-cut 40 Hz  high-cut 220 Hz }
  output { mix 100 % }
  from room.audio -> audio
}
```

`threshold`, `attack`, `hold`, `release` and `channels` stay options of the block. With sections their ranges are wider: attack 0 to 200 ms, hold 0 to 4000 ms, release 1 to 4000 ms.
A value outside the 1.x range (attack 1 to 200 ms, hold 0 to 1000 ms, release 5 to 2000 ms) without sections is an error. `envelope legacy` has no effect with sections.

`threshold` can be a curve (`auto`, `lfo`, `env`), followed at every sample. Without sections a curve is an error.

## How it works

The level of the sound (or of the key) opens the gate when it goes above `threshold`. The gate closes when the level is below `threshold` minus `hysteresis` and `hold` has run out.
Open, the sound passes. Closed, it is turned down by an expander: `(ratio - 1)` dB for every dB under the threshold, with a soft `knee`, never more than `range`.
`attack` is the time the gate takes to go from closed to open, `release` the time to go from open to closed (the whole `range`, at a fixed number of dB per ms). Attack 0 opens at once.
A `range` of 80 dB is fully closed: silence. A `range` of 0 dB lets everything through.

## Sections

| Section | Option | Values | Meaning |
| --- | --- | --- | --- |
| `curve` | `ratio` | 1 to 20 | How far the sound is turned down for every dB under the threshold. 1 leaves it alone. |
| | `knee` | 0 to 24 dB | Width of the soft approach to the threshold. |
| | `range` | 0 to 80 dB | The most the closed gate turns the sound down. 80: silence. |
| | `hysteresis` | 0 to 30 dB | The gate closes this far below the threshold it opens at. |
| `detector` | `mode` | peak, rms | peak: the loudest sample, falling back over `window`. rms: the average power over `window`. |
| | `window` | 1 to 500 ms | Averaging time of rms, or the fall time of a peak. |
| | `link` | 0 to 100 % | 100: one gate for both channels (the louder one), 0: two gates. |
| | `lookahead` | 0 to 50 ms | The gate opens before the transient. No delay is added; closing is not earlier. |
| `key` | `low-cut`, `high-cut` | Hz | The detector hears only this band. Works with and without a key input. |
| | `listen` | off, on | The output is the sound the detector hears. |
| `output` | `mix` | percent or a curve | Gated sound against the sound itself (parallel). |

## Key input

A gate has a `key` input. With one, the level that opens the gate is the level of the key, not of the sound: a kick can open a gate on a guitar. The key filters (`key { low-cut high-cut }`) shape what the detector hears.

## Reduction output

A gate with sections has a second output, `reduction`: a `control<dB>` with 1000 values per second, the largest reduction of the channels in that millisecond in thousandths of a dB (0 where the gate is open or the block is `enabled off`). `mix` is not in it. A gate without sections has no `reduction` output; a wire from it gives lint L014.

## Left out, with why

- Mid-side gating: the middle and the side opened apart do not keep the stereo image of the sound.
- Trigger by a MIDI note: `duck` and the tremolo shape gate cover it, and a note trigger would only be a second key input.
- Named presets: they are fixed mixes of the options above.

Example: `docs/examples/gate-2/song.amplet`.
