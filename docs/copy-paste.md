# Copy and paste blocks

A copy holds the chosen blocks and remembers the song they came from, also when that song is changed or closed.

| Where | Copy | Paste | Paste special |
| --- | --- | --- | --- |
| Block board | Ctrl+C, Ctrl+X, or the menu of a block | Ctrl+V | Ctrl+Shift+V |
| Arrangement | menu of a line: *Copy the blocks of the line* | menu of a line: *Paste blocks* | menu of a line |
| Mixer | menu of an input: *Copy the blocks of this input* | menu of an input: *Paste blocks* | menu of an input |

Ctrl+C and Ctrl+V go to the view that has the focus. In the other views they copy something else, and each keeps its own copy:

| View | What Ctrl+C copies | Where Ctrl+V puts it |
| --- | --- | --- |
| Arrangement and Playlist | the chosen clip: where the block plays, not the block | on the line that is chosen |
| Piano roll | the chosen notes | at the pointer, else at the play position |
| Tracker | the chosen cells | at the cursor |
| Source and text fields | the chosen text | at the caret |

The menu of a knob has *Copy value* and *Paste value*. *Duplicate* of blocks is the same paste of the chosen blocks in the same song. Its key is in the list of shortcuts. *Edit > Paste special* works from every view.

## What Ctrl+V does

- **In the same song** the copy stays connected: it plays the same clip, reads the same curves and gets an input of its own in the mixer, with the level, place and mute of the original, also when the level or the place follows a curve (`gain2 auto(...)`). A control that moves them does not come along.
  An effect without its instrument keeps its input and is not connected to the mixer; drag it to where it should sound. A block that was cut goes back to where it was connected.
- **In another song** the copy brings what it needs to sound the same: its clips, voices, curves, own effects and sends, and its place in the mixer. Helpers, components and plugin
  states that it uses come too. An effect that other blocks use as well stays behind.
- **In another project** its files are copied. The same file is used where it is. When another file has that name, the copy gets a free name (`hit-2.wav`) and the block follows.
- A new name is `lead-2`, `lead-3`. Everything in the copy that reads `lead` reads the new name.
- The status line names what changes or stays behind. One Undo takes the text back; copied files stay in the project.

A song of an older version is brought to the version of this song with its old sound. Blocks of a newer version are refused: migrate the song first. Another tempo leaves times in ms and
seconds as they are. In another meter the notes of a clip keep their beats and are cut at the new bar lines; a formula, a drum pattern, a sequence and a tracker are not rewritten.

## Paste special

One window with what goes along, where it goes, what changes or stays behind, and the text that is added. Enter pastes, Esc changes nothing. A box that is ticked or cleared stays so for
the same kind of paste until the Studio closes. *Only the settings* writes the settings of the copied block in the block that is chosen on the board: notes, files, bytes and what reads
another block are off at first. For another type of block the settings with the same name, kind and unit are listed.

The window also opens for Ctrl+V when there is something to choose or to read: a block that sounds different in the version of this song, or code in a text from outside.

## Text from outside

Text from a web page, a mail or another program can be pasted as blocks: at most 1 MB and 500 blocks. No file is opened for it and its `import` lines are not followed. A setting that
names a place outside the project (a drive, a share, `..`, `.ample`) is left out and named. A file that is not in the project is named. Helpers, components and modules in the text are
shown before they are written.

## In the web Studio

The block board has the same keys, rows and window. On a small screen the window fills it, and Back closes it. The files of blocks of another project come along when both
projects are on this computer and the copy was made in the past day: the clipboard then carries a line with the number of the copy, never a path. They are written when the song
takes the pasted text, so a paste that is refused leaves nothing behind. Without that number the text counts as text from outside.

**Where a copy is kept, and how long.** For such a paste AMPLE keeps the copy in its own folder, in `block-copies` (one file per copy, readable by you alone). A
file holds the song as it was at the copy. It lives one day, and at most eight are kept; older ones are removed when AMPLE starts, at the next copy, and when an
old one is asked for. There is no timer: an AMPLE that is not started and does not copy keeps its last copies until then. Delete the folder to remove them at once.

## Not yet

- MIDI mappings and pad mappings do not go along.
- Another project on a server: its files cannot be copied there, so such a paste is refused.
- The web Studio pastes blocks on the block board only: its Arrangement and Mixer menus have no rows for it.
