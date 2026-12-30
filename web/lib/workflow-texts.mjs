// The words of the behaviours in the settings of both Studios: a title and a name per value. src/Ample.Serendipity/WorkflowTexts.cs says the same;
// spec-tests/workflow/texts.json holds both. A behaviour of web/lib/workflow.mjs without a row here is not offered as a setting. No DOM.

/**
 * Title and value names per behaviour, in the order the settings show them.
 * `only` names the Studio that has it when the other does not; `web` has the values that the web offers, in its own words.
 */
export const BEHAVIOUR_TEXTS = Object.freeze({
  'keys.profile': { title: 'Key set', values: { ample: 'AMPLE', nectar: 'Nectar' } },
  'mouse.scheme': { title: 'Mouse in the editors', values: { ample: 'AMPLE: drag to select or to move the view', nectar: 'Nectar: click to draw, right-click to delete' } },
  'layout': { title: 'Layout of a song', values: { ample: 'One view at a time', nectar: 'All parts in one view' } },
  'block.open': { title: 'A double click on a block', values: { source: 'Shows its lines in the source', editor: 'Opens its editor' } },
  'song.new': { title: 'New song', values: { form: 'Asks for a name and a template first', 'at-once': 'Opens at once and asks for a name when you save' } },
  'song.template': { title: 'A new song starts from', values: { loop: 'Basic loop', beat: 'Beat' } },
  'rack.open': { title: 'Channel rack in a song without a beat', values: { ask: 'Asks before it makes one', make: 'Makes one' } },
  'clip.place': { title: 'A copy of a clip', values: { continue: 'Plays the notes that come next', repeat: 'Plays the same notes again' } },
  'sound.connect': { title: 'Connect new sounds to the mixer',
    values: { on: 'Every new sound', files: 'Only sound files you drop on the board (web)', off: 'Nothing' } },
  'sound.play': { title: 'Play on click',
    values: { on: 'On', off: 'Off', window: 'Open the preview window' } },
  'mixer.mute-right': { title: 'Right click on M in the mixer',
    values: { menu: 'Opens the menu of the channel', solo: 'Plays only that channel' } },
  'playlist.view': { title: 'The Playlist opens with', values: { lines: 'A line for each sound', tracks: 'Free tracks' }, only: 'studio' },
  'transport.modes': { title: 'Choices beside Play', values: { engines: 'Build, Fuse and Pulse', 'pattern-song': 'Pattern and song' } },
  'transport.start': { title: 'Play starts with', values: { last: 'The mode that was used last', build: 'Build', fuse: 'Fuse', pulse: 'Pulse' },
    web: { last: 'The way that was used last', build: 'Exact: builds the song first and sounds like the export', pulse: 'Live: plays without a build, as far as the browser can' } },
  'notes.names': { title: 'Name of middle C', values: { c4: 'C4', c5: 'C5' } },
  'panels.swipe': { title: 'Swipe for panels', values: { on: 'On', off: 'Off' }, only: 'web' },
  'keys.typing': { title: 'Play notes with the computer keyboard', values: { off: 'Off', on: 'On' }, only: 'web' },
  'take.connect': { title: 'Keep writes a take', values: { auto: 'With its sound', ask: 'After a question', off: 'As a clip only' } },
  'typing.layout': { title: 'Computer keyboard as a piano', values: { 'one-row': 'One row of keys', 'two-rows': 'Two rows of keys, two octaves' }, only: 'studio' },
  'roll.ghosts': { title: 'Notes of the other clips in the piano roll', values: { off: 'Hidden', on: 'Shown in grey' }, only: 'studio' },
  'roll.scale': { title: 'Notes of the scale in the piano roll', values: { off: 'Not marked', on: 'Marked' }, only: 'studio' },
  'roll.letters': { title: 'S and K in the piano roll without chosen notes', values: { all: 'Change every note of the clip', selection: 'Change nothing; choose notes first' }, only: 'web' },
  'roll.gestures': { title: 'Drawing and wiping in the piano roll',
    values: { plain: 'Click to draw one step, right-click to delete a note', full: 'Click to draw the last length, drag with the right button to delete' } },
  'knob.wheel': { title: 'The mouse wheel turns a knob', values: { focus: 'After a click on it', hover: 'When the pointer is on it' } },
  'remix.start': { title: 'Remix opens with', values: { code: 'The code', rack: 'The channel rack' }, only: 'web' },
});

export const WORKFLOW_TEXTS = Object.freeze({
  ample: { title: 'AMPLE', line: 'Make music with blocks and code.' },
  nectar: { title: 'Nectar', line: 'Make music with a channel rack, a playlist and a mixer.' },
});
/** What stands under the question of the first start, in both Studios. */
export const WORKFLOW_NOTE = 'This changes the layout, the keys and the mouse. Your song stays the same. You can switch later in the settings.';
/** What stands under the same choice in the settings. */
export const WORKFLOW_SETTINGS_NOTE =
  'This changes the layout, the keys, the mouse and the settings below. Your song stays the same, and so does everything you changed yourself.';
