---
title: Drum steps as full notes
lead: Strength, timing, flams, rolls and chance in a drum grid.
---
## More than hit or rest

A drum grid is one step per character: `x` a hit, `X` an accent, `o` a ghost note, `.` a rest. A step can say more, and every addition is optional, so the grids you already have keep their sound.

| Step | Meaning |
|---|---|
| `x7` | strength 0 to 9 (`x0` is silent, `x9` full) |
| `x<` `x<<` | a little earlier (by the block's `nudge`, 10 % of a step when it is not written) |
| `x>` `x>>` | a little later: lay back |
| `f` | a flam: a soft grace hit just before the main hit |
| `r3` | a roll: 3 even hits inside the step (`r2` to `r32`); `r3-10` makes every next hit softer, `r3+10` louder |
| `x?` `x?30%` | the hit plays with a chance (50 % or 30 %), the same every build; the number is written with its percent sign |
| `x_` `x__` | the hit lasts one or two steps longer |

They combine: `x7>?80%_` is a soft, late hit that plays four times out of five and rings a step longer.

{{amplet A groove with flams, rolls and chance}}
composition "drum steps" { ample 2  tempo 96  master-seed 7 }

drums beat at 1 for 4 {
  kit ample-circuit
  pattern kick:x.....x<..x...... snare:....f.....o.x..r3 hat:x?xx6x?80%xx6x?xx6x?80%xx6x?xx6x?80%xx6x?xx6x?80%xx6
  seed 7
  nudge 15 %
}

master master {
  tail off
  from beat.audio -> audio
}
{{/amplet}}

The chance is drawn from `seed`: the same number gives the same hits, and each voice draws on its own. A roll uses the same rule as the `ratchet` step of the note pipelines. The step editors show the strength of every step and keep the text of every step you do not click.

## Programmed voices

A voice can also be a line that makes its steps: `name = helpers`. The line is turned into a grid when the song is checked and built, so it plays exactly as the grid it makes. A line replaces the voice of the same name in `pattern`; a new name adds a voice.

{{amplet A beat made by helpers}}
composition "drum helpers" { ample 2  tempo 100  master-seed 7 }

drums beat at 1 for 4 {
  kit ample-circuit
  pattern snare:....x.......x...
  kick = euclid(5, 16)
  hat = every(1/8) | accent(every 4) | chance(85%)
  ghosts = snare | shift(1/16) | strength(2) | density(40%, seed=4)
  seed 3
}

master master {
  tail off
  from beat.audio -> audio
}
{{/amplet}}

- **make**: `grid("x...")`, `euclid(hits, steps, rotate=)`, `every(1/8)`, `on(1, 3)`, `off()`, `roll(snare, 1/32)`.
- **change**: `rotate(n)`, `shift(1/16)`, `reverse()`, `invert()`, `density(p, seed=)`, `mutate(p, seed=)`, `humanize(p, seed=)`.
- **strength and feel**: `accent(every 4)`, `strength(n)`, `crescendo`, `decrescendo`, `swing(30%)`, `chance(85%)`, `ratchet(3, where="x...", velocity=-10)`, `flam("x.")`.
- **combine**: `a + b` (layer), `a then b` (one after the other), `choose(a, b, seed=)`, `every(4 bars, fill)` (the last bar of every four is the fill), `variation(n, seed=)`.

A line can follow another voice by its name (`ghosts = snare | ...`). `chance(85%)` writes `?85%` on the hits (two chances multiply: 50 % then 50 % is 25 %), so the block's `seed` decides, exactly as for a written `x?`. The step editors show a programmed voice read-only with the steps it makes; **Bake to grid** writes them into the pattern as plain steps and removes the lines. A line that cannot be made into steps is the error AMP2102.
