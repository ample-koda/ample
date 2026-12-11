# Macro

The `macro` block is Plaits of Mutable Instruments (MIT, Emilie Gillet) played by notes. This page lists what `harmonics` selects in the
engines where it picks a patch or a ratio.

`harmonics`, `timbre` and `morph` can be a curve (auto, lfo, env). The module reads them once per block of 12 samples at 48 kHz, so a
curve on `harmonics` changes the chord of `chords` and `string-machine` during a note. `chiptune` takes the chord at each trigger in the
`ping` and `gate` modes (its arpeggio), and every block in `drone` and `free`.

```
macro pads {
  from chord-notes.notes -> notes
  engine chords
  harmonics auto(1:20, 5:80)
}
```

## six-op-1, six-op-2, six-op-3: the patch

`harmonics` picks one of the 32 patches of the bank: patch *n* (0 to 31) from `harmonics` = n / 32.64 up to (n + 1) / 32.64 (the module
multiplies by 1.02, so the last patch starts below 100 %). The value in the table is the middle of that range. A `six-op-bank` file replaces
the bank, with the same steps.

| harmonics | six-op-1 | six-op-2 | six-op-3 |
|---|---|---|---|
| 2 % | SOLID BASS | E.PIANO 1 | CLICK 124 |
| 5 % | Mooger Low | FENDER 1 | \*Hammond 1 |
| 8 % | LeaderTape | WINTRHODES | E.ORGAN 3 |
| 11 % | MORHOL TB1 | RS-EP C | 60-S ORGAN |
| 14 % | BASS 3 | \*Mark III | OPTIC 28 |
| 17 % | BILL BASS | CLAV-E.PNO | PIPES 1 |
| 20 % | BASS 1 | SYN-CLAV | PIPES 3 |
| 23 % | ELEC BASS | CLAVINET | PIPES 2 |
| 26 % | S.BAS 27.7 | PIANO 5 | JX-33-P |
| 29 % | RESONANCES | GRD PIANO1 | SOUNDTRACK |
| 32 % | SYN-BASS 2 | STEINWAY | ICE PAD 2 |
| 35 % | PRC SYNTH1 | GUIT ACOUS | M1 PADS |
| 38 % | CROMA 2 | SITAR | CARLOS 2 |
| 41 % | ANALOG 4 | KOTO | SOFT TOUCH |
| 44 % | ANALOG A | HARPSICH 1 | \*Planets |
| 47 % | ANALOG 6 | CLAV 3 | CIRRUS |
| 51 % | CS 80 | XYLOPHONE | ENTRIX |
| 54 % | INSERT 1 | MARIMBA | MAL POLY |
| 57 % | SPIRAL | VIBE 1 | Textures 6 |
| 60 % | DX-TROTT | GLOKENSPL | Etherial5a |
| 63 % | GASHAUS | BELL C | 'Airy' |
| 66 % | RING DING | BELLS | BORON A |
| 69 % | PAPAGAYO | TUB BELLS | VANGELIS 1 |
| 72 % | WINEGLASS | GONG 2 | STRINGS C |
| 75 % | AMYTAL | KETTLE 6 | STRINGS 3 |
| 78 % | FAIRLIGHT | MID DRM 3 | STRINGS 2 |
| 81 % | \*PPG\*Vol.1 | ORI DRUM 1 | STRINGS 7 |
| 84 % | \*PPG\*Vol.2 | WOOD 6 | FULL STRIN |
| 87 % | \*Fairl. 3 | LATN DRM 4 | SYN-ORCH |
| 90 % | \*Vocoder 2 | CIMBAL | BRASS 1 |
| 93 % | \*Sequence | SYNDM 25.8 | BRASS 6 BC |
| 97 % | Bounce 4 | B.DRM-SNAR | BR TRUMPET |

Six-op-1 holds basses and synths, six-op-2 keys, mallets and drums, six-op-3 organs, pads, strings and brass. The names are those stored in
the banks of the module.

## fm: the frequency ratio

`harmonics` sets the ratio of the modulator to the carrier. The module reads a table of 129 steps at `harmonics` x 128: the ratio holds
still on the ranges below and slides between them.

| harmonics | ratio | semitones |
|---|---|---|
| 0.0 % to 1.6 % | 0.5000 (1/2) | -12 |
| 2.3 % to 3.9 % | 0.5046 | -11.84 |
| 10.2 % to 11.7 % | 0.7071 (√2/2) | -6 |
| 14.8 % to 16.4 % | 0.7854 (π/4) | -4.18 |
| 22.7 % to 24.2 % | 1.0000 (1) | 0 |
| 25.0 % to 26.6 % | 1.0093 | 0.16 |
| 32.8 % to 34.4 % | 1.4142 (√2) | 6 |
| 37.5 % to 39.1 % | 1.5708 (π/2) | 7.82 |
| 42.2 % to 43.8 % | 1.7500 (7/4) | 9.69 |
| 46.9 % to 48.4 % | 2.0000 (2) | 12 |
| 49.2 % to 50.8 % | 2.0186 | 12.16 |
| 53.9 % to 55.5 % | 2.2500 (9/4) | 14.04 |
| 58.6 % to 60.2 % | 2.7500 (11/4) | 17.51 |
| 60.9 % to 62.5 % | 2.8284 (2√2) | 18 |
| 64.1 % to 65.6 % | 3.0000 (3) | 19.02 |
| 66.4 % to 68.0 % | 3.1416 (π) | 19.82 |
| 69.5 % to 71.1 % | 3.4641 (2√3) | 21.51 |
| 74.2 % to 75.8 % | 4.0000 (4) | 24 |
| 77.3 % to 78.9 % | 4.2426 (3√2) | 25.02 |
| 82.0 % to 83.6 % | 4.7124 (3π/2) | 26.84 |
| 85.2 % to 86.7 % | 5.0000 (5) | 27.86 |
| 89.8 % to 91.4 % | 5.6569 (4√2) | 30 |
| 97.7 % to 100.0 % | 8.0000 (8) | 36 |
