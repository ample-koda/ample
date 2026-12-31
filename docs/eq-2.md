# Equalizer 2.0

> An `eq` without sections is the 1.x three-band tone control and sounds as before.

```
eq tone {
  low { gain 4 dB  hz 200 Hz  q 1 }
  mid { gain -3 dB  hz 1200 Hz  q 2 }
  high { gain 2 dB  hz 4000 Hz }
  output { gain -1 dB }
  from mix.audio -> audio
}
```

With sections the three bands are biquads (a low shelf, a peak, a high shelf), run as the bands of the [parametric EQ](peq-2.md). Each band has a section with its gain, its corner and its Q. What a section leaves out is the flat option of the block: `low`, `mid` and `high` are the gains, `low_hz` and `high_hz` the corners (the mid centre has no flat option: halfway between the corners). Writing a value in both places is an error (AMP2267); the quick fix removes the flat option and the section keeps the value. `rounding` and `channels` have no effect with sections.

## Sections

| Section | Option | Values | Meaning |
| --- | --- | --- | --- |
| `low` | `gain` | -12 to 12 dB | Gain of the low shelf. Empty: `low`. Takes a curve. |
| | `hz` | 40 to 2000 Hz | Corner of the low shelf. Empty: `low_hz`. Takes a curve. |
| | `q` | 0.1 to 18 | Steepness: 0.71 is the plain shelf, higher adds a bump at the corner. Takes a curve. |
| `mid` | `gain` | -12 to 12 dB | Gain of the mid band. Empty: `mid`. Takes a curve. |
| | `hz` | 20 to 20000 Hz | Centre of the mid band. Empty: halfway between the corners. Takes a curve. |
| | `q` | 0.1 to 18 | Width of the band (0.8). Takes a curve. |
| `high` | `gain`, `hz`, `q` | as low | Gain, corner (1000 to 12000 Hz, empty: `high_hz`) and steepness of the high shelf. |
| `output` | `gain` | -24 to 24 dB | Level after the bands. |

Example: `docs/examples/eq-2/song.amplet`.
