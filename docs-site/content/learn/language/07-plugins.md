---
title: Plugins
order: 70
lead: A song can play a CLAP, VST3 or legacy 2.x plugin. The song names it, you approve the file.
---
## What a plugin is here

A plugin is a program made by someone else that makes or changes sound: a synthesiser, a reverb, a delay. AMPLE runs CLAP, VST3 and legacy 2.x plugins, and plugins of its own Standard. Two blocks use them: `plugin-instrument` plays notes, `plugin-effect` changes the sound that comes in.

Plugins run in the native Studio. The web version, a server and the command line do not run them: they play the stored take of the block, and say so when there is none.

{{shot studio-native-dark | The native Studio | The Studio (Serendipity) with a song as a graph of blocks, in the dark theme.}}

## Use a plugin in a song

{{amplet A plugin instrument and a plugin effect}}
composition "Plugins" { ample 3  tempo 100  master-seed 1 }

midi-clip chords at 1 for 1 {
  notes "1:0:4:60:90 1:0:4:64:90 1:0:4:67:90"
}

plugin-instrument pad {
  plugin "eu.example.pad"
  version "1"
  from chords.notes -> notes
}

plugin-effect space {
  plugin "clap.example.reverb"
  from pad.audio -> audio
}

master output {
  from space.audio -> audio
}
{{/amplet}}

The song names the plugin and the version it needs. It never names a program or a path: the program is found on your computer. Without the plugin, the block plays its stored take, and the check says which plugin is missing.

Plugins are on in a song of `ample 3`. A song of an older version switches them on with `features { plugins on }` on the composition line. In Settings, Plugins, plugin support can be switched off for the whole computer.

## Where AMPLE looks

A plugin of the Standard is found in its own folder. CLAP, VST3 and legacy 2.x files are found in the scan folders of the computer. The scan folders are set in the plugin manager; they belong to the computer, never to a song or a project.

## The approval

A plugin runs with your rights. AMPLE starts or scans a plugin file only after you approved that exact file. The approval is by the hash of the file: the same name with other contents asks again. The list is kept per computer, in your user folder.

A plugin that crashes or hangs is blocked by its hash until you unblock it.

## Knobs and state

The knobs of a plugin are lines of the block (`preset`, `settings`, `gain`, `tail`). The block also keeps the state of the plugin, its patch as the plugin saved it, so the song sounds the same on another computer with the same plugin. A plugin with more than one output bus has `out2` to `out4` next to `audio`.

A plugin that is missing, or older than the song needs, does not change a stored take. The take stays, and the block says it is out of date.

## What runs where

| Where | Plugin |
|---|---|
| Studio, playing and building | runs |
| Web, server, command line | plays the stored take |
| Pulse | runs in the Studio, see [Pulse settings](#/learn/ample/language/pulse-settings) |

## The Windows installer

The installer puts the plugin glue programs next to the Studio, one for 64-bit and one for 32-bit plugins. They load the plugin files in a separate process, so a plugin that crashes does not take the Studio with it.

{{ample Blocks that run plugins | plugin-instrument, plugin-effect, /learn/ample/language/tail=Tail}}
