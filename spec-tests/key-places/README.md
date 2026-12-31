# Keys from another bar (G8)

Small songs without packs, one per block that listens to a key or has two sounds side by side, in `ample 1`, `2` and `3` (`<block>-a<version>.amplet`). They are for a comparison with the released 0.3.2: build each
with that release and with the current code, and the samples of `song.wav` are the same, also after `ample migrate`.

Each song has the block seven times, summed at -12 dB, so one take can be compared by its name:

| block | its own sound | its key |
| --- | --- | --- |
| `late` | from bar 1 | an instrument at bar 5 |
| `early` | from bar 5 | an instrument at bar 1 |
| `bus` | from bar 5 | a bus with the late instrument and the one at bar 1 |
| `sent` | from bar 1 | a send with the late instrument |
| `both` | from bar 5 | the same send |
| `echoed` | from bar 1 | a delay behind that send |
| `twice` | from bar 5 | a second send behind that send |

`both` and `twice` sound the same in the older and in the new reading of the whole song. They guard a mix of the two: a send that keeps the older one above a block without the word.

`gate` and `limiter` without sections did not listen to their key before `ample 4`; `gate-sections` and `limiter-sections` did. `plugin-effect` has no song here: it needs a plugin.
`crossfade` has other forms, for its two sounds follow the same rule (`a` and then `b`): `late` (bar 1 and an instrument at bar 5), `early` (bar 5 and bar 1), `together` (both at bar 5),
`bus` (bar 5 and the bus), `placed` (the same with `at 5 for 4`), `sent`, `echoed` and `twice` (as above).
`vocoder` has the same forms as `crossfade` (its carrier and then its voice) and `carried` (`at 5 for 4`, the carrier through the bus).
`KeyPlaceTests` migrates every song and compares the sound.
