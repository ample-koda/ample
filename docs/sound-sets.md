# Playing an instrument of another song

Desktop Studio, Keyboard panel. The keys can play an instrument of another song while your own song stays open. The other song is a sound set.

## Choosing
- Open the Instrument menu and choose **From another song...**. The list has the last used, favourites, open songs and the songs of the project. Search finds songs, instruments and types.
- Click an instrument to play it with its own effects. The button says `instrument - song`. The star keeps the song as a favourite in every project; the cross closes the set.
- On a Launchkey the two buttons left of the pads go through the instruments of the set.
- Choosing a block of your own song closes the set.

## What plays
- The pads play the drums of your own song.
- The effects of the instrument come along, up to the first mixer. Effects on the whole mix of the other song do not.
- The set is the other song as it was when you chose it. A later change of that song is heard after you choose it again. Effects in beats follow the tempo of your song.

## Changing a sound
- A knob turned while a set sound plays changes that sound for now: an encoder of a Launchkey, or a MIDI Learn knob that is set to the instrument or an effect after it.
- The other song is not changed: not its file, not its open text, not its Undo.
- The panel says how many values changed. **Reset** puts the values of the other song back.
- A change belongs to that sound (song and instrument). It stays when you choose another sound and come back, and is gone when the Studio closes or on Reset.
- When the other song changed on disk, a changed value still wins for its own parameter; a value that is not in the new text any more is dropped and the panel says so.
- Cannot change: a plugin, a block that is not on the way of the instrument, a value that follows a formula, a control or a curve. The display says which.

## Keep
- Keep puts the instrument in your song with its settings, its effects, and its level and pan, and a new clip with what you played. The second take goes into the same block.
- The blocks have the changed values, written as text, as of the moment you keep. It is one step of Undo. Built, it sounds like what you heard. Play take uses the same values.
- Drums of a set become a pattern of 64 steps a bar.
- An instrument of a song in another project plays without its effects. Keep brings its effects and its files; the plan names the effects you did not hear.
- The files are copied into your project first. The same file is not copied again; a name that is taken by another file gets a free one. Undo takes the text back, the files stay.
- In a project on a server Keep gives Clip only for such an instrument.
