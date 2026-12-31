# Chorus 2.0

> A `chorus` without sections is the 1.x chorus and sounds as before.

```
chorus wide {
  depth 4 ms
  mix 60 %
  voices { count 4  delay 18 ms  dry 100 % }
  lfo { rate 1/4  shape sine }
  stereo { spread 80 %  phase 90 deg }
  feedback { amount 20 % }
  tone { low-cut 150 Hz  high-cut 9000 Hz }
  from pad.audio -> audio
}
```

`depth` (now 0 to 30 ms), `period`, `mix` and `channels` stay options of the block. `depth` and `period` take a curve. The sound is always stereo.

## Sections

| Section | Option | Values | Meaning |
| --- | --- | --- | --- |
| `voices` | `count` | 1 to 8 | Moving copies, spread evenly over one cycle of the movement. |
| | `delay` | 1 to 80 ms | Delay the copies move around. |
| | `dry` | 0 to 100 % | Level of the sound itself. Not written: 100 % minus `mix`, as the chorus without sections. |
| `lfo` | `rate` | Hz or a note value | 0.01 to 20 Hz, or `1/4`, `1/8d`, `1 bar`. Empty: `period`. |
| | `shape` | triangle, sine, saw, square, random | random glides between a new value every cycle. |
| `stereo` | `spread` | 0 to 100 % | How far the copies are spread between left and right. |
| | `phase` | 0 to 360 deg | How far the right side is ahead in the movement. |
| `feedback` | `amount` | -90 to 90 % | Part of the copies that goes back into the delay. |
| `tone` | `low-cut`, `high-cut` | Hz | Filters on the copies (0: off). |
| `voices` | `model` | ample, stereo-ensemble | `ample` is the moving chorus of this page. `stereo-ensemble`: see below. |
| `stereo-ensemble` | `depth` | 0 to 100 % (50) | The length of the twelve delays. |
| | `level` | 0 to 100 % (100) | The level of the copies; the sound itself is at 100 % minus 0.65 times this. |

## The StereoEnsemble model

`voices { model stereo-ensemble }` swaps the moving chorus for the Airwindows StereoEnsemble (MIT, Chris Johnson): twelve fixed delays of prime
lengths, six from the left and six from the right, each panned to its own place, so one sound turns into a wide group of players without any
wobble. It reads only its own section:

```
chorus band {
  voices { model stereo-ensemble }
  stereo-ensemble { depth 40 %  level 80 % }
  from keys.audio -> audio
}
```

- `depth` scales every delay by 0.66 + depth / 3: 50 % gives about 25 to 140 ms at 44.1 kHz. The lengths are counted in samples, as in the plugin,
  so at 48 kHz they are a little shorter in time; above 88.2 kHz the plugin works out every second (third, fourth) sample and fills in between, and
  so does AMPLE.
- `level` is the plugin's FXlevel.
- The flat `depth`, `period` and `mix` and the other sections are not read with this model: writing one is the error AMP2106, and so is a
  `stereo-ensemble` section without the model.
- When to pick it: for width and size without the pitch wobble of a chorus (pads, strings, a doubled vocal). Pick `ample` for the classic moving
  chorus.

The model is equal to StereoEnsemble compiled from its own sources, double for double (only the plugin's dither noise on digital silence, far
below 16 bits, is left out). It plays live in Pulse and in the browser, and depth and level turn without emptying the lines.

The movement runs on the song clock: a range of bars sounds like the same bars of the whole song.

Example: `docs/examples/chorus-2/song.amplet`.
