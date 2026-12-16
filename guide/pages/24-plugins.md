---
title: Plugins
summary: Play a song's notes or sound through a plugin of another maker, and know what AMPLE asks before it runs one.
---

# Plugins

A plugin is a program made by someone else that makes or changes sound: a synthesiser, a reverb, a delay. AMPLE can run CLAP, VST3 and legacy 2.x plugins, and plugins of its own Standard. Two blocks use them: `plugin-instrument` plays notes, `plugin-effect` changes the sound that comes in.

Plugins run in the native Studio (Serendipity). The web version, a server and the command line do not run them: they play the stored take of the block, and say so when there is none.

## Use a plugin in a song

```
composition "space" { ample 3  tempo 100  master-seed 1 }

midi-clip chords at 1 for 1 {
  notes 1:0:4:60:90 1:0:4:64:90 1:0:4:67:90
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
```

The song names the plugin and the version it needs. It never names a program or a path: the program is found on your computer. Without the plugin, the block plays its stored take, and the check says which plugin is missing.

Plugins are on in a song of `ample 3`. A song of an older version switches them on with `features { plugins on }` on the composition line. In Settings, Plugins, you can switch plugin support off for the whole computer.

## Where AMPLE looks

A plugin of the Standard is found in its own folder. CLAP, VST3 and legacy 2.x files are found in the scan folders of this computer. You choose those folders in the plugin manager; they belong to the computer, never to a song or a project.

## The approval

A plugin is a program that runs with your rights. AMPLE starts or scans a plugin file only after you approved that exact file. The approval is by the file's hash: the same name with other contents asks again. The list is kept per computer, in your user folder.

A plugin that crashes or hangs is blocked by its hash until you unblock it.

## Knobs and state

The knobs of a plugin are lines of the block (`preset`, `settings`, `gain`, `tail`). The block also keeps the state of the plugin, its patch as the plugin saved it, so the song sounds the same on another computer that has the same plugin. A plugin that gives more than one output bus has the outputs `out2` to `out4` next to `audio`.

A plugin that is missing, or older than the song needs, does not change a stored take. The take stays, and the block says it is out of date.

## What the Windows installer adds

The installer puts the plugin glue programs next to the Studio, one for 64-bit and one for 32-bit plugins. They load the plugin files in a separate process, so a plugin that crashes does not take the Studio with it.

Next: [Float takes](float-takes), the precision between blocks.
