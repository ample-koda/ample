# Parametric EQ 2.0

> A `peq` without sections is the 1.x EQ and sounds as before.

```
peq master-eq {
  band1_type lowcut
  band1_hz 40 Hz
  band2_gain -3 dB
  band2_hz 300 Hz
  band 1 { slope 24 }
  band 7 { hz 3200 Hz  gain 4 dB  q 2  stereo mid }
  band 8 { type highshelf  hz 10000 Hz  gain 3 dB  stereo side }
  output { gain -1 dB }
  from mix.audio -> audio
}
```

The flat options `band1_type` to `band6_q` stay. A `band N` section adds to a band, or overrides what the flat option says. Bands 7 and 8 exist only as sections.

## Sections

| Section | Option | Values | Meaning |
| --- | --- | --- | --- |
| `band N` (1 to 8) | `type` | auto, peak, lowshelf, highshelf, notch, lowcut, highcut, bandpass, tilt | auto: the type of `bandN_type` (bands 7 and 8: peak). bandpass lets one band through. tilt lowers the lows and lifts the highs by half the gain each (below 0 the other way). |
| | `hz`, `gain`, `q` | 20 to 20000 Hz, -24 to 24 dB, 0.1 to 18 | Empty: the flat option. Each takes a curve (`auto`, `lfo`, `env`). |
| | `enabled` | on, off | off leaves the band out. |
| | `slope` | 6, 12, 18, 24, 36, 48 | dB per octave of lowcut and highcut. 12 is one filter with `q`; the others are Butterworth filters and `q` sets the peak at the corner of the steepest one. bandpass takes 12, 24, 36, 48. |
| | `stereo` | stereo, mid, side, left, right | The part of the sound the band works on. |
| | `dynamic` | off, above, below | above: the gain only comes in when the sound at the band frequency is above `threshold`; below: when it is below. |
| | `threshold` | -80 to 0 dB | Level where a dynamic band starts. |
| | `ratio` | 1 to 20 | Over the threshold by x dB the gain moves by x times (1 - 1/ratio) dB, up to `gain`. |
| | `attack`, `release` | 0.1 to 500 ms, 1 to 5000 ms | Speed of the level detector. |
| `output` | `gain` | -24 to 24 dB | Level after the last band. |
| `phase` | `mode` | minimum, linear | minimum: the bands as filters. linear: no phase shift. |
| | `quality` | low, medium, high | Length of the linear-phase filter: 2048, 8192 or 32768 taps. |
| | `follow-curves` | off, on | on: bands with a curve and dynamic bands work in linear phase (see below). Default off. |

The detector listens where the band works: a bandpass at the frequency for peak, notch, bandpass and tilt bands, below the corner for a low shelf, above it for a high shelf.
Dynamic bands act on peak, shelf and tilt bands (a cut or a notch has no gain to move).

## Linear phase

`phase { mode linear }` replaces the filters by one symmetric FIR filter per part (left and right with the stereo bands, mid, side) whose magnitude is the response of the bands. Nothing is shifted in phase, so
transients and low bands keep their shape. The filter delays the sound by half its length: 23, 93 or 372 ms at 44.1 kHz for low, medium and high. The build moves the output back by that delay, so the block lines up with the rest of the song;
the Studio panel shows the delay. A band that follows a curve and a dynamic band are refused in this mode (AMP5351) unless `follow-curves on` is set.

In Live mode the Studio plays linear phase as the build makes it, the delay of the filter plus 256 samples behind: 29, 99 or 377 ms at 44.1 kHz for low, medium and high,
and twice the filter's part of it when a band works on mid or side. A chain may be 100 ms behind, the sound card's own delay included
(Fuse settings; it can be raised); a block that needs more plays its recording. With the standard limit low plays live, and medium and high play their recording on most cards.

### Following curves

`phase { mode linear  follow-curves on }` lets bands with a curve and dynamic bands work in linear phase. The bands are read on a fixed grid of the song clock, every 1/8 of the filter length counted from the first sample: 256, 1024 or 4096 samples (6, 23 or 93 ms at 44.1 kHz) for low, medium and high. Each grid point gets its own filter, and the sound is the two filters around it crossfaded with a straight line, so a move faster than the grid is smoothed to the grid. A dynamic band reads its detector at the grid points. The delay stays the one of the fixed filter. A band that does not move gives the fixed filter exactly, sample for sample. The cost is counted before any work: the filters made times their points may not pass 400 million (about 19 minutes of sound per part at medium quality; left and right count as two parts), else the block is refused with the numbers (AMP5351). The Studio panel shows the redesigns per second.

Example: `docs/examples/peq-2/song.amplet`.
