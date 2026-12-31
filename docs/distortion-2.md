# Distortion 2.0: the Airwindows saturation models

> A `distortion` without sections is the 1.x distortion and sounds as before, byte for byte.

`saturation { model ... }` picks the saturation the block runs. The default, `ample`, is the plain distortion set by `drive`, `mode`, `tone`, `level` and `mix`.
The other six are translations of plugins of Airwindows (Chris Johnson, MIT licence) and read only the section of their own name:

```
distortion warm {
  saturation { model tube2 }
  tube2 { input 0.5  tube 0.5 }
  from piano.audio -> audio
}
```

The knobs are the plugins' own, 0 to 1, with the plugins' own start values. The flat options of the plain distortion (`drive`, `mode`, `tone`, `level`, `mix`) and the
sections of the other models next to a model are an error (AMP2106), as is a model section without its model. `enabled` and `channels` stay options of the block.
The knobs are plain numbers (a curve on a knob is not read). A mono source stays mono.

| Model | Section | Knobs (start value) | What it does |
|---|---|---|---|
| `density3` | `density3` | `density` 0, `highpass` 0, `output` 1, `dry-wet` 1 | A saturation with a density control: below 0.2 an even-harmonic curve (1 - cos), 0.2 the sound as it is, above it a sine saturation. `highpass` takes the lows out before the curve. |
| `purestdrive` | `purestdrive` | `drive` 0 | A sine saturation that lets less in when the sample before was low or of the other sign, so the highs stay bright. 0 is the sound as it is. |
| `mackity` | `mackity` | `in-trim` 0.1, `out-pad` 1 | The sound of a desk's input stage: a high pass, a low pass at 19 kHz, a fifth-power soft clip and a second filter. `in-trim` 0.1 is unity. |
| `tube2` | `tube2` | `input` 0.5, `tube` 0.5 | A tube: an asymmetric clip, a power curve (`tube` sets the power, 1 to 10) and a hysteresis stage. |
| `desk4` | `desk4` | `overdrive` 0.27, `hi-choke` 0.18, `power-sag` 0.26, `frequency` 0.54, `output-trim` 0.84, `dry-wet` 1 | A mixing desk channel: a power sag that follows the level (a rectified level over a window of `frequency`, which thins and clamps loud passages), a slew limiter that rounds the fast edges (`hi-choke`), and a sine drive (`overdrive`) trimmed to match. |
| `peaksonly` | none | none | PeaksOnly of Airwindows: four allpass delays in a row, each preceded by an arc sine that turns the peaks into rounded, folded-over shapes; it has no knobs, so it has no section (`saturation { model peaksonly }` is the whole block). The level is scaled to 0 dB at full blast. |

## How exact it is

The code is the `processDoubleReplacing` of each plugin, in the same order of operations and the same `double` type, with the knobs held as floats as the plugins hold them.
Left out: the dither and the denormal noise (the plugins put a random number in a sample below 1.18e-23). The sound is 16 bit in and out, the samples are
divided by 32768 and multiplied back.
Checked against the plugins compiled with g++ (the unmodified sources, fed a fixed signal in one block, a hash over every output double):

- `density3`, `tube2` and `purestdrive` at its start value, `mackity` at 44.1 kHz: the same bits as the plugin (C# and JavaScript).
- `purestdrive` with a drive and `mackity` at 48 kHz: the sine and the tangent come from AMPLE's own functions (the same bits on every machine) that differ from the C
  library in the last bit, so the output is within 1e-14 of the plugin (at most 2.2e-16 and 3.9e-15 measured; one 16 bit step is 3e-5). C#, JavaScript and the live
  twin are the same bits as each other.
- `desk4`: the sine and cosine come from AMPLE's own functions (the same bits on every machine), a few units in the last place from the C library, and the slew limiter and the drive divide by small numbers, so the output is within 1e-13 of the plugin (at most 8.7e-15 measured over 40000 frames at 44.1, 48, 88.2 and 96 kHz). C#, JavaScript and the live twin are the same bits as each other.
- `peaksonly`: the arc sine is AMPLE's own (`EngineMath.Asin`, the fdlibm algorithm: the same bits on every machine) and differs from the C library in the last bit for about 6 in 100 values. Four arc sines in a row meet the clip at +-1, where an error of one bit grows, so the output is within 1e-12 of the plugin (at most 7e-14 measured over 40000 frames at 44.1, 48, 96 and 88.2 kHz; one 16 bit step is 3e-5). C#, JavaScript and the live twin are the same bits as each other.

The live twin (Pulse), the preview in the browser and Remix run the same code, so what you hear while playing is what the build writes.

## Cost of the live twin

Measured with the twin cost bench of `plan/pulse-live` (Release, one thread, stereo, 44.1 kHz, buffer 480, 10 s, median of 5 runs, a shared machine with a load of 60 to 80 on 12 cores):

| Model | CPU seconds per second of audio (median, best) | Faster than realtime | Bytes allocated per second of audio |
|---|---|---|---|
| density3 | 0.0043, 0.0030 | 230x | 0 |
| purestdrive | 0.0050, 0.0049 | 200x | 0 |
| mackity | 0.0197, 0.0046 | 51x (best 215x; the median is a loaded run) | 0 |
| tube2 | 0.0058, 0.0023 | 170x | 0 |
| peaksonly | 0.0082, 0.0081 | 122x | 0 |
| desk4 | 0.0374, 0.0224 | 27x (best 45x; a loaded run) | 0 |

The bench is `The_twin_cost_in_seconds_per_second_of_audio` in `tests/Ample.Engine.Tests/DistortionSaturationTests.cs` (`AMPLE_TWIN_BENCH=1`). The models do not oversample.

## Credits

Density3, PurestDrive, Mackity, Tube2, PeaksOnly and Desk4: Airwindows, <https://github.com/airwindows/airwindows>, MIT, `LICENSES/airwindows.txt`.
