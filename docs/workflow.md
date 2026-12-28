# Workflows: AMPLE and Nectar

With the **AMPLE** workflow you make music with blocks and code. With the **Nectar** workflow you make music with a channel rack, a playlist and a mixer.

A workflow gives a group of settings their first value. You can change each setting yourself, and your own value stays when you switch. The workflow does not change your song or how it sounds.

## Choosing one

- AMPLE asks at the first start of a new project. **Not now** gives you the AMPLE workflow. The question does not come back.
- Web Studio: **Workflow, layout and keys** in the command palette.
- AMPLE Studio for Windows: the AMPLE menu, **Workflow**, or Settings, **Workflow**.
- A project can set a workflow in its project settings. Switch off **Projects may choose the workflow** to use your own in every project.

In the Windows Studio, a setting with your own value says so in Settings, with a button to use the workflow's value again.

Shortcut keys you changed yourself stay the same. If you already used the second key profile of the Windows Studio, you keep those keys. Your other settings are those of AMPLE.

## What differs

| Setting | AMPLE | Nectar |
|---|---|---|
| Key set | AMPLE | Nectar |
| Mouse in the editors | drag to select or to move the view | click to draw, right-click to delete |
| Layout of a song | one view at a time | all parts in one view |
| Double click on a block | shows its lines in the source | opens its editor |
| New song | asks for a name and a template | opens at once and asks for a name when you save |
| New song starts from | Basic loop | Beat |
| A new clip of what you played | asks before it is connected | is connected without a question |
| A new sound | is connected only when it is a dropped sound file, on the web | is connected to the mixer |
| Right click on M in the mixer | opens the menu | plays only that channel |
| S and K in the piano roll without chosen notes | change every note of the clip | change nothing |

The full list is `web/lib/workflow.mjs`, with a twin in `src/Ample.Serendipity/Workflow.cs`; `spec-tests/workflow/behaviours.json` holds what both must say.

## Keys of Nectar

| Key | What |
|---|---|
| Space | Play or pause |
| Ctrl+Shift+B | Build |
| Ctrl+Shift+Enter (Windows) | Build and play |
| F5 | Playlist |
| F6 | Channel rack |
| F7 | Piano roll |
| F8 | Sounds |
| F9 | Mixer |
| L | Pattern or song |
| R | Record |
| Ctrl+M | Metronome |
| Ctrl+P | Count-in |
| Ctrl+B | Duplicate what is selected |
| Ctrl+D | Deselect |
| Ctrl+R | Export the song as WAV |
| Ctrl+Shift+R | Export the song as MP3 |
| F12 | Close the loose windows |
| Ctrl+N (web: Alt+Shift+N) | Save a new version: song_2, song_3 |
| Ctrl+T (web: Alt+Shift+T) | Play notes with the computer keyboard |

In the Nectar layout, F5, F6 and F9 show or hide a part of the song. The web Studio has other keys for Ctrl+T and Ctrl+N, because the browser uses those.

## A new song without a question

In the Windows Studio, a new song can open without asking for a name. Its file is called `untitled-1.amplet` until you save it with a name. If you change nothing, the file is removed when you close the song.

## A song from another program

**Bring a song from another program** makes a song from one MIDI file and a WAV per track. AMPLE does not read the project files of other programs. Effects, automation and plugins are not copied. You still hear them in the WAV files.

- Each track becomes a line, connected to a mixer and a master.
- If a WAV has the same name as a track of notes, you hear the WAV. The notes are kept, but they make no sound.
- Drums play the General MIDI sound pack.

## Remix

A song has tabs for the **Channel rack**, the **Piano roll** and the **Code**. Click a step in the rack to change it in the code. The browser remembers the tab you used last. A beat with several patterns has a rack for each pattern.

Choose the workflow in the menu of the logo. With **Workflow: Nectar** a song opens in the rack, and a new project starts with a beat. Remix does not use the choice you made in the Studio.
