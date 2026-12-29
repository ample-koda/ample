# What each plugin format can do in AMPLE

What one plugin can do can be less: not every plugin has a second input, extra outputs or a window. A VST3 plugin in a song of ample 3 or older keeps the older host,
which has no pressure, no extra outputs and leaves a sidechain out with a warning.

| | CLAP | VST3 (from ample 4) | Legacy 2.x | AMPLE Standard |
|---|---|---|---|---|
| Notes and velocity | yes | yes | yes | yes |
| Controllers, pitch bend and channel pressure | yes: as MIDI | yes: only what the plugin gives a controller to | yes | yes |
| Pressure per note | yes: as MIDI | no | yes | yes |
| Note expression per note | no | no | no | no |
| Sidechain (the key input) | yes: the second input of the plugin | yes: the second input of the plugin | no: the key is left out, with a warning | yes |
| Extra outputs (out2 to out5) | yes | no | yes | yes |
| A parameter changes on its own frame | yes | yes | yes: once per 64 frames | yes: the plugin decides |
| Changes the plugin makes itself | yes: while its window is open | yes: live, and a preset while its window is open | yes: while its window is open | yes |
| The plugin is told that it plays live or renders a build | yes: from ample 4 | yes | no | no |
| Another latency while it plays | yes: while it plays live, and the block is placed with it from the next start | yes: while it plays live, and the block is placed with it from the next start | no | no |
| State | yes | yes: the sound and the page of the window | yes | yes |
