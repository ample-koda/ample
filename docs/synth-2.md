# Synth 2.0

> project's `experimental` setting). A `synth` without sections is the small 1.x synth and sounds exactly as before.

A `synth` that has sections is built from the parts of a real synthesizer: oscillators with unison, up to three filters, envelopes, LFOs, a modulation matrix, macros and an accent.

```
synth lead {
  from clip.notes -> notes
  gain -9 dB
  voice { mode legato  glide legato 55 ms  voices 8 }
  accent { threshold 120  amount 100 % }
  osc 1 { wave saw  unison { voices 5  detune 18 cents  curve supersaw  spread 90 % } }
  osc 2 { wave pulse  pulse-width 35 %  tune -12  level -6 dB }
  filter 1 { type lowpass  model ladder  slope 24  cutoff 500 Hz  resonance 30 %  env-amount 50 % }
  env 1 { attack 1 ms  decay 190 ms  sustain 10 % }
  amp { attack 2 ms  decay 120 ms  sustain 80 %  release 60 ms }
  lfo 1 { shape sine  rate 5 Hz  delay 450 ms  fade 700 ms }
  macro 1 { name "Bright"  value 40 % }
  mod 1 { from lfo1  to osc1.pitch  amount 3 % }
  mod 2 { from macro1  to filter1.cutoff  amount 80 % }
  mod 3 { from accent  to filter1.cutoff  amount 35 % }
}
```

`gain`, `enabled` and `channels` stay options of the block. The flat options of the 1.x synth (`wave`, `attack`, `decay`, `sustain`, `release`, `detune`, `cutoff`) are ignored next to sections
(AMP2106, a warning).

## Sections

| Section | What it does |
|---|---|
| `voice` | `mode` (poly, mono, legato), `voices`, `priority`, `steal`, `glide` (off, always or legato, then a time) and `glide-curve`. |
| `accent` | `threshold` (a velocity from 1 to 127) and `amount`: a note at or above the threshold is an accent. The source `accent` is 1 on those notes and 0 on the others. |
| `osc N` | An oscillator (1 to 8): `wave` (sine, triangle, saw, saw-down, square, pulse, white, pink, brown, wavetable, sample), pitch (`octave`, `tune`, `fine`, `key-tracking`, `fixed`, `ratio`), `level`, `pan`, `phase`, `sync`, `ring`, `am`, `quality`, `table` and `position`, `sample`, and `filter` (1 or 2, the filter of a split routing). Its `unison { ... }` section holds `voices`, `detune`, `curve`, `spread`, `blend`, `pitch-spread` and `phase`. |
| `filters` | `routing` (serial, parallel, split) and `mix`. |
| `filter N` | A filter (1 to 3): `type`, `model` (clean, ladder, diode), `slope`, `cutoff`, `resonance`, `drive`, `gain`, `vowel`, `key-tracking`, `velocity`, `env` and `env-amount`. |
| `shaper` | A waveshaper per voice (also in the sampler 2.0): `type` (soft, hard, fold, tube, asym, bits, rate, quantise), `drive` (0 to 48 dB), `bias`, `mix`, `place` (before or after the filters), and `bits`, `downsample` or `steps` for the last three types. `quality normal` (the default) removes the aliasing of the curve types with first-order antiderivative anti-aliasing; `draft` skips it. bits, rate and quantise are made to alias. |
| `amp` | The envelope of the loudness: delay, attack, hold, decay, sustain, release, their curves, `tension`, `retrigger`, `velocity`, `velocity-attack` and `key-scaling`. |
| `env N` | An envelope (1 to 8) with the same options as `amp`, or a multi-point envelope with `points`, `loop-start`, `loop-end` and `sustain-point`; `output` (unipolar or bipolar) and `invert`. |
| `lfo N` | An LFO (1 to 8): `shape` (including custom with `points`), `rate` or `sync`, `width`, `phase`, `delay`, `fade`, `retrigger`, `output` and `seed`. `retrigger free` runs the LFO on the clock of the song, from bar 1 (also with later tempos and meters), not from the first bar of the block (`free-phase`, below). |
| `macro N` | A knob (1 to 8): a `name` and a `value`. Use it as a source in `mod`. |
| `mod N` | A slot of the modulation matrix: `from`, `to`, `amount`, `curve`, `via` (another source that scales the amount) and `smooth`. |

### A mono voice

```
synth bass {
  from clip.notes -> notes
  voice { mode mono  priority last  glide legato 40 ms }
  osc 1 { wave saw }
  filter 1 { type lowpass  model ladder  cutoff 200 Hz  env-amount 25 % }
  env 1 { attack 1 ms  decay 200 ms  sustain 0 % }
  amp { attack 2 ms  decay 100 ms  sustain 80 %  release 80 ms }
}
```

`mode mono` starts the envelopes at every note, `legato` only when no other key is held. `priority` (last, highest, lowest) is the held key that sounds.

`env-amount` counts in percent of four octaves: 100 % opens the filter four octaves at the top of the envelope, 25 % one octave (200 Hz to 400 Hz here),
and a negative value closes it. Every option with its range is in `spec/templates/synth.json`.

## The modulation matrix

A `mod` slot sends a source to a destination. Sources: `env1`-`env8`, `lfo1`-`lfo8`, `macro1`-`macro8`, `velocity`, `release-velocity`, `key`, `aftertouch`, `poly-aftertouch`, `modwheel`,
`pitchbend`, `x`, `y`, `pressure`, `age` (seconds since the note began), `random` (one value per note, from the song seed), `constant`, `accent` and `cc0`-`cc127`.
The controllers `cc0`-`cc127` follow the controllers of the clip per sample (`cc "74=auto(1:20, 2:100)"` on the midi-clip; 0 where the clip writes none). A slot can shape one with `curve`, `smooth` and a `via` source.
Destinations: `oscN.pitch`, `fine`, `level`, `pan`, `width`, `position`, `phase`, `ring`, `am`, `unison.detune`, `unison.spread`, `unison.blend`, `unison.pitch-spread`;
`filterN.cutoff`, `resonance`, `drive`, `gain`, `vowel`; `filters.mix`; `envN.delay`, `attack`, `hold`, `decay`, `sustain`, `release`; `lfoN.rate`, `depth`, `width`; `amp.level`, `pan`, `pitch`;
`shaper.drive` (dB), `shaper.bias` and `shaper.mix` (%), when the block has a `shaper`.
The cutoff is moved in octaves (an amount of 100 % is 8 octaves), the pitch in semitones; the other destinations move over their own range.

What is read once when a note starts: the times and the sustain of an envelope and the rate and pulse width of an LFO. Everything else follows the sources frame by frame.
The source `follow` is an envelope follower on the sound connected to the `key` input (`from kick.audio -> key`): a kick can duck or open the synth. `voice { follow-attack 5 ms  follow-release 100 ms }` sets how fast it reacts. Without a sound on `key`, a slot with `follow` is an error. The key does not make the synth an effect: it stays an instrument.

## Free phases and the clock of the song

An LFO with `retrigger free` and an oscillator or an operator with `phase-mode free` do not start at a note: they run on the clock of the song, from bar 1. A clip that begins in bar 4 meets such an LFO three bars on, a range build (`--preview`) has the phase of the whole song, and a song with later tempos or meters counts its time as the song does (an LFO in Hz in seconds, a synced one in quarter notes of the tempo that holds). Up to ample 3 the count began at the first bar of the block, so a clip in bar 4 sounded as one in bar 1. The `free-phase` line of the block chooses: `free-phase song` (the default from ample 4) or `free-phase ample-legacy-v0.3.2` (the old count). Migrating a song writes the old word only into a synth or sampler that has a free phase and does not begin in bar 1. The same holds for the sampler 2.0.

## Old songs, and moving a 1.x synth

A song that wrote a 1.x synth builds exactly as before. `ample synth upgrade song.amplet lead` shows how a 1.x synth block would look as a 2.0 block (the wave becomes `osc 1`, a
detune two unison voices, the envelope `amp`, the cutoff a one-pole `filter 1`) and says what is not the same; `--write` changes the song. The 2.0 engine is not the 1.x engine:
the result is close, not identical, so listen before you keep it.

## Limits

At most 8 oscillators, unison voices per oscillator (the project limit unison, 16 by default), 3 filters, 8 envelopes, 8 LFOs, 8 macros and 32 modulation slots per synth, and the product of voices, oscillators
and unison voices at most 65,536. A wavetable or sample that is not built in is a WAV file of the project, read from its folder only. The same notes and seed always give the same samples
on every machine.
