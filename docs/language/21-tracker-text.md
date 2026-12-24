# Tracker text

The music of a [`tracker` block](../tracker.md) as text: in a file `name.ampletracker`, or in the song between the braces of `source { }`. Both hold the same text.
It holds everything that a module file holds, so a module that is made into text and saved as a module again keeps its music.
Samples are WAV files next to it.

```ampletracker
tracker 1
title "Night Train"
format it
speed 6  tempo 125
volume 128  mix 48  separation 128
flags instruments

channel 1 "Lead" pan 100
channel 2 "Bass" pan 128 volume 48

sample 1 "bell" opl 21 31 4F 00 F2 D2 52 73 00 00 0C 00

instrument 1 "Bell" {
  map C-0..B-9 = 1
  volume-envelope on sustain 1..1 { 0:64 10:48 30:0 }
  nna fade  fadeout 32
}

pattern 0 "Intro" rows 16 {
   0  1 C-5 01 v64 | 2 C-3 01
   4  1 E-5 01 ... G04
   8  1 ===        | 2 ... .. v32
}

sequence 1 "Main" { 0 0 } restart 0
```

In a song:

```amplet
composition "Inline" { ample 4  tempo 125  master-seed 1 }

tracker tune at 1 for 1 {
  source {
    tracker 1
    title "Inline"
    format it
    speed 6  tempo 125
    channel 1 "Lead"
    sample 1 "bell" opl 21 31 4F 00 F2 D2 52 73 00 00 0C 00
    pattern 0 "A" rows 16 {
       0  1 C-5 01 v64
       8  1 G-5 01 v64
    }
    sequence 1 "Main" { 0 }
  }
}

master out {
  from tune.audio -> audio
}
```

The body of `source` ends at the `}` that stands at the same indent as the word `source` (AMP7102 when there is none). A block takes `file` or `source`, not both (AMP7101).

## The version
The first statement is `tracker 1`. This is the version of the text, not that of the song: an `ample 3` song and an `ample 4` song read it the same. A `tracker` block itself always reads as `ample 4`.
A text with a higher number is refused with AMP7002.

## A row
`   4  1 E-5 01 v40 G04 | 2 C-3 01` is row 4: the cell of channel 1, then the cell of channel 2. After the number of the channel come up to four columns, with spaces between them.

| Column | Written as | Empty |
| --- | --- | --- |
| Note | `C-0` to `B-9`, `C#5`; `===` note off, `^^^` note cut, `~~~` note fade | `...` |
| Instrument | two or three decimal digits: `01` | `..` |
| Volume column | a letter and a decimal number: `v64` volume, `p32` pan; more letters by format | `...` |
| Effect | the letter or digit of the format and two hexadecimal digits: `G04`, `A0F` | `...` |

- `C-5` is the middle C of a module. A flat is not written: `D#5`, not Eb.
- `v00` is a volume of nothing; `...` leaves the volume as it is. `G00` and `...` differ too.
- Rows and channels go up. A row that is not there is empty. `16 *` is an empty row that is written, for a comment behind it.
- `PC  02 005 500` sets parameter 5 of plugin slot 2 to 500 of 999, `PCs` slides to it (MPTM).
- `.05` is a number without an effect (S3M), `?0A12` an effect that the format does not know. Both are kept.
- The effects are in [the tracker block](../tracker.md#effects).

## Statements
| Statement | What it is |
| --- | --- |
| `tracker 1` | the version; always first |
| `title "..."`, `artist "..."`, `message { }` | texts; each line of a message begins with `\|` |
| `format mod\|s3m\|xm\|it\|mptm` | whose effect letters and limits hold |
| `profile name +quirk -quirk` | which program it plays as, with single behaviours on or off |
| `made-with "..."`, `origin "file" sha256=...` | where it came from; nothing is read from it |
| `speed`, `tempo`, `volume`, `mix`, `separation`, `rows-per-beat`, `rows-per-measure`, `swing`, `tempo-mode` and more | settings of the song |
| `flags ...` | switches of the format, such as `linear-slides`. An IT module with `instrument` sections needs `flags instruments`; without it a cell names a sample |
| `channel 2 "Bass" pan 128 volume 48` | a channel: `pan 0..256` or `surround`, `volume 0..64`, `muted`, `plugin`, `color #rrggbb` |
| `sample 1 "bass" file "night/01-bass.wav" rate 8363 ...` | a sample, or an FM sound with `opl` and its bytes |
| `instrument 1 "Bass" { }` | which sample each key plays, envelopes, what a new note does (`nna`, `dct`, `dca`), fade, filter, tuning, plugin |
| `pattern 0 "Intro" rows 64 { }` | a pattern; `rows-per-beat`, `rows-per-measure`, `swing` and `color` go before the brace |
| `sequence 1 "Main" { 0 1 + 2 - } restart 0` | an order list: pattern numbers, `+` is skip, `-` is the end; more than one makes subsongs |
| `tuning 1 "..." type ... { ratios }` | a scale for instruments (MPTM) |
| `plugin 1 "..." { }` | a plugin slot |
| `macros { }`, `midi-map { }` | what `Z` effects do; parameters linked to controllers |
| `history { }`, `chunk ... { }`, `raw-periods ... { }` | parts of the original file that make it whole again |
| `fill pattern 0 channel 1 rows 0..63 instrument 1 = <notes>` | a note expression that AMPLE turns into cells before the text is read |

Statements may stand in any order; the formatter puts them in this one. A comment begins with `#` after a space or at the start of a line, and stays where it is.

## Samples
`sample 1 "bass" file "night/01-bass.wav" rate 8363 volume 64 loop 1200..5400 sustain 0..800 ping-pong`

- The path is relative to the text, with `/`, and stays in the project: no `..`, no drive letter (AMP7020).
- WAV with 8 or 16 bits, one or two channels. A WAV with 24 bits or float is rounded to 16 bits and AMP7022 says so.
- `rate` is the rate at which the sample sounds as `C-5`. Without it the rate of the WAV counts.
- `sha256=...` behind the path is a check: when the file was changed somewhere else, AMP7025 stops the build instead of playing something else.
- `opl 21 31 4F 00 F2 D2 52 73 00 00 0C 00` is a sound of the FM chip, and needs no file.

## Values
A number outside the range of its field is an error (AMP7003) that names the range; nothing is clamped. A value that AMPLE can play but the `format` cannot store is a warning (AMP7004), and an export lists it.

## Formatting
`ample fmt file.ampletracker` aligns the columns and keeps every comment. `ample fmt song.amplet` does the same for `source { }`. A row is one line however long it is, so a comparison of two versions shows the rows that changed.

## Messages
AMP7000 to AMP7094 are about the text: [Diagnostics](08-diagnostics.md) has them all. `ample tracker check file.ampletracker` lists them with line and column.
