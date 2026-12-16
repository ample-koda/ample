---
title: Physical models of STK
lead: Winds, strings, FM instruments, bars, a voice and shakers from the Synthesis ToolKit.
---
## What physical does

The `physical` block plays physical models of the Synthesis ToolKit (STK) by Perry R. Cook and Gary P. Scavone, ported to C#. `model` picks one:

- `clarinet`: a reed on a bore. `pressure` is the breath: from the velocity, a fixed percent, or a curve that every held note follows.
- `stifkarp`: a plucked string. `pickup` is where it is heard, `sustain` how long it rings, `stiffness` how far the high partials go sharp.
- Winds, all blown while the note is held and all driven by `pressure`: `flute` (`jet`), `saxofony` (`reed`, `aperture`, `blow-position`), `brass` (`lip`, `slide`), `recorder` (`softness`, `breath-cutoff`), `blowbotl` (a bottle), `blowhole` (a clarinet with a `tonehole` and a `vent`) and `whistle` (a pea in a can: `fipple-pitch`, `fipple-gain`, `blow-pitch`; it sounds two octaves above the note). `noise`, `vibrato` and `vibrato-rate` work on most of them; `auto` keeps each model's own setting.
- `bowed`: a bowed string. `bow-pressure` (0 % lifts the bow) and `bow-position`; `pressure` is the speed of the bow.
- Plucked strings: `plucked` (Karplus-Strong), `sitar`, `mandolin` (two strings plucked by a recording of a mandolin body: `body`, `detune`, `mic`) and `guitar` (strings that share a body: `coupling`; notes go to the strings in turn, and `voices` is the number of strings).
- FM instruments of four operators: `rhodey` (Fender Rhodes), `wurley` (Wurlitzer), `tubebell`, `beethree` (an organ), `hevymetl`, `percflut` (a percussive flute) and `fmvoices` (a sung vowel). `modulation` is the level of the modulators, `crossfade` the balance of the operator pairs, `vowel` the vowel of `fmvoices`.
- `modalbar`: a struck bar. `preset` picks marimba, vibraphone, agogo, wood1, reso, wood2, beats, two-fixed or clump; `hardness`, `position` and `stick` change the strike.
- `bandedwg`: banded waveguides, `preset` bar, tuned-bar, glass or bowl. Plucked by default; a `pressure` in percent bows it.
- `flute` presets, each a finished flute sound from C4 to E6 (legato, one voice):
  - `velvet`: breath noise only in the attack, almost no vibrato.
  - `velvet-pure`: velvet without breath noise.
  - `crystal`: a steady breath noise and a clear vibrato.

  An option written next to `preset` overrides the preset's value.
- `voicform`: a sung voice, a pulse and noise through four formants. `vowel`, `noise`, `vibrato`.
- `mesh2d`: a struck 2D mesh, a drum head. `size` and `position`; the pitch of a note is not used.
- `resonate`: noise through a resonance at the pitch of the note. `resonance` sets how narrow it is.
- `shakers`: many small objects in a shell. `instrument` picks one of 23 (maracas, cabasa, tambourine, sleigh-bells, guiro, water, angklung and others); the pitch of a note is not used.

Each note is a note-on with its pitch and velocity; the end of the note is a note-off with `release` as its velocity. Up to `voices` notes sound at once.

{{amplet A clarinet with a slow vibrato}}
composition "physical clarinet" { ample 2  tempo 90  master-seed 3 }

midi-clip phrase {
  notes "1:0:1:62:90 1:1:1:65:80 1:2:2:69:100"
  bars 2
}

physical reed {
  from phrase.notes -> notes
  model clarinet
  vibrato 30 %
  vibrato-rate 4.5 Hz
}

master output {
  from reed.audio -> audio
}
{{/amplet}}

{{amplet A bowed string and a flute}}
composition "physical duo" { ample 2  tempo 80  master-seed 3 }

midi-clip low {
  notes "1:0:2:55:100 1:2:2:59:90 2:0:4:62:110"
  bars 2
}

midi-clip high {
  notes "1:0:1:74:90 1:1:1:76:80 1:2:2:79:100 2:0:4:78:90"
  bars 2
}

physical strings {
  from low.notes -> notes
  model bowed
  vibrato 3 %
}

physical air {
  from high.notes -> notes
  model flute
}

mixer mix {
  from strings.audio -> audio1
  from air.audio -> audio2
}

master output {
  from mix.audio -> audio
}
{{/amplet}}

{{amplet A flute preset with more vibrato}}
composition "velvet flute" { ample 3  tempo 96  master-seed 5 }

midi-clip tune {
  melody "a4:1 b4:1 c5:1 d5:1 e5:2 d5:2"
  bars 2
}

physical flute {
  from tune.notes -> notes
  model flute
  preset velvet-pure
  vibrato 20 %
}

master output {
  from flute.audio -> audio
}
{{/amplet}}

{{amplet A Rhodes and a marimba}}
composition "physical keys" { ample 2  tempo 96  master-seed 3 }

midi-clip chords {
  notes "1:0:2:57:85 1:0:2:60:80 1:0:2:64:85 1:2:2:55:80 1:2:2:59:75 1:2:2:62:80"
  bars 1
}

midi-clip line {
  notes "1:0:0.5:76:95 1:0.5:0.5:74:85 1:1:1:72:90 1:2:0.5:71:80 1:2.5:0.5:72:85 1:3:1:76:95"
  bars 1
}

physical keys {
  from chords.notes -> notes
  model rhodey
}

physical bars {
  from line.notes -> notes
  model modalbar
  preset marimba
  hardness 60 %
}

mixer mix {
  from keys.audio -> audio1
  from bars.audio -> audio2
}

master output {
  from mix.audio -> audio
}
{{/amplet}}
