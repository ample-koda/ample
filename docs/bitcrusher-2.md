# Bitcrusher 2.0: the Airwindows lo-fi models

A `bitcrusher` without sections is the 1.x bitcrusher and sounds as before, byte for byte.

`crusher { model ... }` picks the lo-fi effect the block runs. The default, `ample`, is the plain bitcrusher set by `bits`, `downsample` and `mix`.
The others are translations of plugins of Airwindows (Chris Johnson, MIT licence) and read only the section of their own name:

```
bitcrusher grit {
  crusher { model bitglitter }
  bitglitter { input 0.5  glitter 0.4  output 0.5  dry-wet 0.8 }
  from piano.audio -> audio
}
```

The knobs are the plugins' own, 0 to 1, with the plugins' own start values. The flat options of the plain bitcrusher (`bits`, `downsample`, `mix`) and the
sections of other models next to a model are an error (AMP2106), as is a model section without its model. `enabled` and `channels` stay options of the block.
The knobs are plain numbers (a curve on a knob is not read). A mono source stays mono.

| Model | Section | Knobs (start value) | What it does |
|---|---|---|---|
| `bitglitter` | `bitglitter` | `input` 0.5, `glitter` 0, `output` 0.5, `dry-wet` 1 | A sine saturation into two sample-and-hold stages (the second one on the halfway point between two samples, at a golden-ratio rate), each followed by a fixed bit reduction (step 1/600 and 1/375), the two blended and darkened a little. `glitter` sets how long a sample is held (a divide of 3 at 0 up to 130 at 1, at 44.1 kHz). `input` and `output` run from -18 to +18 dB, 0.5 is unity. |
| `derez5` | `derez5` | `derez` 1, `trim` 1, `square` 0, `bright` 1, `bassis` 0, `output` 1 | A de-rez that follows the signal: a point is held for a number of samples that the run of the signal in one direction limits (`derez` sets the most, `trim` how much longer than the run it may be held), the line between two held points can be squared (`square`), and a bezier filter takes the top (`bright`) and the bass (`bassis`) off before and after. All at their start values it is the sound as it is. |
| `pockey2` | `pockey2` | `defreq` 0, `derez` 0.66, `dry-wet` 1 | A mu-law bitcrusher with a rate reducer: the signal is compressed with the mu-law curve, cut to 16 to 65536 steps (`derez`, 4 to 16 bits), expanded again, and held for a number of samples (`defreq`, the knob is cubed: 0 holds nothing, 1 holds 32 samples at 44.1 kHz) with a blend of the held value that depends on how fast the signal moves. |

## How exact it is

The code is the `processDoubleReplacing` of each plugin, in the same order of operations and the same `double` type, with the knobs held as floats as the plugins hold them.
Left out: the dither and the denormal noise (the plugins put a random number, at most about 5e-8, in a sample below 1.18e-23: digital silence in is silence out here). The sound is 16 bit in and out, the samples are
divided by 32768 and multiplied back. One thing the plugin does is kept as it is: its `lastSample` is never written, so it stays 0 and the held sample is mixed with it.
Checked against the plugins compiled with g++ (the unmodified sources, fed a fixed signal in one block, a hash over every output double):

- `pockey2`: all five settings measured (44.1, 48 and 96 kHz) is within 1e-14 of the plugin (largest difference measured over all frames 6.7e-16): the mu-law decode is a power of 256 with a fractional exponent, and the logarithm and that power come from EngineMath, a few units in the last place from the C library. C# and the JavaScript twin agree with each other bit for bit.
- `derez5`: all ten settings measured (44.1, 48, 88.2 and 96 kHz, every knob) give the same bits as the plugin (C# and JavaScript).
- `bitglitter`: five of the eight settings measured (start values at 44.1 and 48 kHz, and three others at `input` and `output` 0.5) give the same bits as the plugin (C# and JavaScript).
- The other three of `bitglitter` (another `input` or `output`, and one setting at 48 kHz) are within 1e-14 of the plugin (at most 7e-18, 1.1e-16 and 4.4e-16 measured): the sine and the
  power of the gain knobs come from AMPLE's own functions (the same bits on every machine) that differ from the C library in the last bit. One 16 bit step is 3e-5 and the
  plugin's own quantising step 1.7e-3; no step went the other way. C#, JavaScript and the live twin are the same bits as each other.

The live twin (Pulse), the preview in the browser and Remix run the same code, so what you hear while playing is what the build writes.

## Cost of the live twin

Measured with the twin cost bench of `plan/pulse-live` (Release, one thread, stereo, 44.1 kHz, buffer 480, 10 s, median of 5 runs, a shared machine with a load of 60 to 80 on 12 cores):
`pockey2` 0.0429 CPU seconds per second of audio (best 0.0398): 23 times faster than realtime, 0 bytes allocated per second of audio.
`derez5` 0.0076 CPU seconds per second of audio (best 0.0068): 131 times faster than realtime, 0 bytes allocated per second of audio.
`bitglitter` 0.0395 CPU seconds per second of audio (best 0.0384): 25 times faster than realtime, 0 bytes allocated per second of audio. The cost is the plugin's own
quantising loops (a step is subtracted until the sample is past zero, up to about 600 times per sample, to keep the plugin's bits). The bench is
`The_twin_cost_in_seconds_per_second_of_audio` in `tests/Ample.Engine.Tests/BitcrusherLofiTests.cs` (`AMPLE_TWIN_BENCH=1`).

## Credits

BitGlitter, DeRez5 and Pockey2: Airwindows, <https://github.com/airwindows/airwindows>, MIT, `LICENSES/airwindows.txt`.
