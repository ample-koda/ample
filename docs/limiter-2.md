# Limiter 2.0

> A `limiter` without sections is the 1.x limiter and sounds as before.

```
limiter master-bus {
  ceiling -1 dB
  release 150 ms
  lookahead 8 ms
  input { gain 6 dB }
  time { attack 5 ms  hold 10 ms  curve smooth }
  curve { knee 4 dB }
  detector { true-peak on  oversample 4 }
  clip { amount 25 %  shape tanh }
  output { mix 100 % }
  from mix.audio -> audio
}
```

`ceiling`, `release`, `lookahead` and `channels` stay options of the block. With sections their ranges are wider: release 1 to 4000 ms, lookahead 0 to 100 ms.
The ceiling is -24 to 0 dB; a value outside is an error.
A value outside the 1.x range (release 10 to 1000 ms, lookahead 1 to 20 ms) without sections is an error.

The samples stay under the ceiling at every setting. The look-ahead adds no delay: the gain is down before the peak arrives.

Between two samples the sound can be higher than both: the true peak. On a loud, bright drum beat a ceiling of -1.5 dB gave a true peak of +1.7 dBTP.
`detector { true-peak on }` counts those peaks too (the same beat: -0.7 dBTP). The `limiter` value of `master` has no such setting: for a ceiling in
dBTP, put a `limiter` block with this section before the master.

## Sections

| Section | Option | Values | Meaning |
| --- | --- | --- | --- |
| `input` | `gain` | -12 to 36 dB or a curve | Level added before limiting. The ceiling does not move, so the sound gets louder. |
| `time` | `attack` | 0 to 100 ms | How long the gain takes to come down; at most `lookahead`. 0: at once. |
| | `hold` | 0 to 1000 ms | The gain stays down this long before release. |
| | `auto-release` | off, on | Short peaks let go quickly, long limiting slowly; `release` is the longest time. |
| | `curve` | smooth, linear, fast, slow | How the gain comes back: exponential, the same dB per ms, exponential and about three times quicker, or the 1.x way (a slow start). |
| `curve` | `knee` | 0 to 24 dB | Width of the soft approach to the ceiling. |
| `detector` | `true-peak` | off, on | Peaks between the samples count. |
| | `oversample` | 2, 4, 8 | The factor of true-peak. |
| | `link` | 0 to 100 % | 100: one gain for both channels, 0: two limiters. |
| `clip` | `amount` | 0 to 100 % | How much the peaks are rounded off at the ceiling before limiting. |
| | `shape` | tanh, sine | tanh bends from below the ceiling; sine keeps the sound as it is up to half the ceiling. |
| `key` | `low-cut`, `high-cut` | Hz | The detector hears only this band. Works with and without a key input. |
| | `listen` | off, on | The output is the sound the detector hears. |
| `output` | `mix` | percent or a curve | Limited sound against the sound itself (parallel). |
| | `auto-gain` | off, on | Takes `input gain` off again after limiting. |

## Key input

A limiter has a `key` input. With one, the level the limiter acts on is the level of the key, not of the sound; the sound is turned down by what the key needs to stay under the ceiling. Then the ceiling is only a rule for the key: the sound can pass it.

## True-peak

`true-peak on` finds the level of the sound between its samples with a windowed-sinc filter on a copy played `oversample` times as fast. The gain is applied at the sample rate.
The function is shared (`TruePeak`): the length of the filter is its argument.

- From `ample 4` the filter has 32 taps. Measured on bright drums and on noise, the sound stays within about 0.2 dB of the ceiling by ffmpeg's meter.
- `ample 1` to `3`, and a block with `true-peak-filter ample-legacy-v0.3.2`, keep 16 taps. They read the brightest peaks too low, so such a sound could pass the ceiling by up to
  1 dB. A larger `oversample` does not help: the length of the filter is what counts.

`true-peak on` in the `master` does the same for the ceiling of its `limiter`, in every version, with 32 taps. It is off unless it is written, and it looks 16 samples further ahead
when it plays live. The live preview that runs in the browser has no such master yet and says so.

What `ample build` and the sound check say as the true peak is read as Annex 2 of ITU-R BS.1770 asks (4 times the rate, a filter of 48 taps). A finer meter can read about
0.3 dB more in noise, because that filter rounds off the highest tones.

## Reduction output

A limiter with sections has a second output, `reduction`: a `control<dB>` with 1000 values per second, the largest reduction of the channels in that millisecond in thousandths of a dB (0 where nothing happens or the block is `enabled off`). `input gain`, `auto-gain` and `mix` are not in it. A limiter without sections has no `reduction` output; a wire from it gives lint L014.

## Left out, with why

- A ratio and a noise gate inside the limiter: the compressor 2.0 and the gate do this. A limiter with a ratio is a compressor.
- Named styles: they are fixed mixes of attack, release curve, knee and clip, which are all options here.
- Look-ahead above 100 ms: it would only be a delay.
- Dither and bit depth: they belong to the export, not to the effect.
- An input threshold: it is `input gain` with the opposite sign.
- Mid-side limiting: limiting the middle and the side apart cannot hold the ceiling on left and right.
- Sustain: `hold` and `auto-release` do that.

Example: `docs/examples/limiter-2/song.amplet`.
