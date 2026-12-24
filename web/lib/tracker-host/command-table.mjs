// Every command and every panel value of the tracker editor, once: the menus, the dialogs and the panels of the web Studio and Remix are drawn from it. The twin of
// src/Ample.Serendipity/Tracker/TrackerCommandTable.cs; spec-tests/tracker-ui/menu.json holds the two together.
//
// A field: its name in the command (or the word of the tracker text), the label, its kind (int, number, text, lines, choice, bool, note, path, ints, numbers, color; with a
// question mark it may be left empty), its range, what the box starts with, and the words of a choice. A context field is taken from the editor.
const field = (name, title, kind, range = null, initial = '', choices = '') => Object.freeze({
  name, title, kind, type: kind.replace('?', ''), optional: kind.endsWith('?'), min: range ? range[0] : null, max: range ? range[1] : null,
  initial, words: choices ? choices.split(',') : [],
});
const context = (name) => field(name, '', 'context');
const command = (op, menu, title, help, fields) => Object.freeze({ op, menu, title, help, fields });
// byWord: the operation takes the word and the value as text (field, value); else it has a field per value
const panel = (place, op, key, byWord, fields) => Object.freeze({ place, op, key, byWord, fields });

/** The commands, in the order of the menus. */
export const COMMANDS = Object.freeze([
  command('set', 'Cell', 'Set a cell', 'Writes the note, instrument, volume or effect that you type.', [
    context('pattern'), context('row'), context('channel'), field('note', 'Note', 'text?'), field('instrument', 'Instrument', 'text?'),
    field('volume', 'Volume', 'text?'), field('effect', 'Effect', 'text?'),
  ]),
  command('set-many', 'Cell', 'Set many cells', 'Writes several cells in one step, as a chord does.', []),
  command('type-note', 'Cell', 'Type a note', 'Writes a note and moves on by the edit step.', [
    context('pattern'), context('row'), context('channel'), field('note', 'Note', 'note', null, 'C-5'), context('instrument'),
    field('jump', 'Rows down', 'int', [0, 64], '1'),
  ]),
  command('clear', 'Selection', 'Clear', 'Empties the selected columns.', [context('sel')]),
  command('paste', 'Selection', 'Paste', 'Writes the copied cells at the cursor.', [
    context('pattern'), context('row'), context('channel'), field('block', 'Cells', 'lines'),
    field('mode', 'How', 'choice', null, 'overwrite', 'overwrite,mix,mix-it,flood,insert'),
    field('fields', 'Columns (n i v e p)', 'text', null, 'nivep'),
  ]),
  command('transpose', 'Selection', 'Transpose...', 'Moves the notes by semitones, or by the steps of their tuning.', [
    context('sel'), field('steps', 'Semitones', 'int', [-120, 120], '1'),
  ]),
  command('change-instrument', 'Selection', 'Change instrument...', 'Sets the instrument of the cells that have one, or adds to it.', [
    context('sel'), field('to', 'Instrument (empty: add)', 'int?', [1, 255]), field('delta', 'Add', 'int', [-255, 255], '0'),
  ]),
  command('interpolate', 'Selection', 'Interpolate...', 'Fills a column in even steps between the first and the last selected row.', [
    context('sel'), field('column', 'Column', 'choice', null, 'volume', 'note,volume,effect'),
  ]),
  command('amplify', 'Selection', 'Amplify or fade...', 'Scales volumes, evenly or from the first row to the last.', [
    context('sel'), field('percent', 'Percent', 'number', [0, 1000], '100'),
    field('fadeIn', 'Percent at the first row', 'number?', [0, 1000]), field('fadeOut', 'Percent at the last row', 'number?', [0, 1000]),
    field('shape', 'Shape', 'choice', null, 'linear', 'linear,exponential'),
    field('keep', 'Leave notes without a volume alone', 'bool', null, 'false'),
  ]),
  command('randomize', 'Selection', 'Humanize...', 'Adds a random number to a column, the same for the same seed.', [
    context('sel'), field('column', 'Column', 'choice', null, 'volume', 'note,instrument,volume,effect'),
    field('amount', 'At most', 'int', [1, 255], '4'), field('seed', 'Seed', 'int', [0, 2147483647], '1'),
  ]),
  command('reverse-rows', 'Selection', 'Reverse', 'Turns the selected rows around.', [context('sel')]),
  command('swap-channels', 'Selection', 'Swap two channels...', 'Swaps two channels in the selected rows.', [
    context('sel'), field('a', 'Channel', 'int', [1, 127], '1'), field('b', 'With channel', 'int', [1, 127], '2'),
  ]),
  command('grow', 'Selection', 'Expand to double length', 'Puts an empty row behind every row; the last half is lost.', [context('sel')]),
  command('shrink', 'Selection', 'Shrink to half length', 'Keeps every second row.', [context('sel')]),
  command('spread', 'Selection', 'Spread...', 'Puts empty rows behind every row.', [
    context('sel'), field('factor', 'Times as long', 'int', [2, 16], '3'),
  ]),
  command('find-replace', 'Selection', 'Find and replace...', 'Changes every cell that matches, in the selection, the pattern or the song.', []),
  command('insert-row', 'Rows', 'Insert rows', 'Pushes the rows from the cursor on down.', [
    context('pattern'), context('row'), context('channels'),
    field('mode', 'What happens to the end', 'choice', null, 'shift', 'shift,resize'), field('count', 'Rows', 'int', [1, 1024], '1'),
  ]),
  command('delete-row', 'Rows', 'Delete rows', 'Pulls the rows under the cursor up.', [
    context('pattern'), context('row'), context('channels'),
    field('mode', 'What happens at the end', 'choice', null, 'shift', 'shift,resize'), field('count', 'Rows', 'int', [1, 1024], '1'),
  ]),
  command('rotate', 'Rows', 'Rotate...', 'Turns the selected rows down; what leaves the end comes in at the start.', [
    context('sel'), field('rows', 'Rows down', 'int', [-1023, 1023], '1'),
  ]),
  command('order-set', 'Orders', 'Set the pattern...', 'Lets an order play another pattern; -1 is skip, -2 is end.', [
    context('order'), context('sequence'), field('pattern', 'Pattern (-1 skip, -2 end)', 'int', [-2, 3999], '0'),
  ]),
  command('order-insert', 'Orders', 'Insert an order...', 'Puts an order in; -1 is skip, -2 is end.', [
    context('order'), context('sequence'), field('pattern', 'Pattern (-1 skip, -2 end)', 'int', [-2, 3999], '0'),
  ]),
  command('order-delete', 'Orders', 'Delete orders', 'Takes orders out of the list; their patterns stay.', [
    context('order'), context('sequence'), field('count', 'Orders', 'int', [1, 4000], '1'),
  ]),
  command('order-move', 'Orders', 'Move orders...', 'Moves orders to another place in the list.', [
    context('order'), context('sequence'), field('to', 'New place', 'int', [0, 3999], '0'),
    field('count', 'Orders', 'int', [1, 4000], '1'),
  ]),
  command('order-duplicate', 'Orders', 'Repeat orders', 'Repeats orders behind themselves.', [
    context('order'), context('sequence'), field('count', 'Orders', 'int', [1, 4000], '1'),
  ]),
  command('make-unique', 'Orders', 'Make unique', 'Gives this order its own copy of the pattern.', [context('order'), context('sequence')]),
  command('sequence-add', 'Orders', 'Add a sequence...', 'Adds an order list: a subsong.', [
    field('name', 'Name', 'text'), field('copyOf', 'Copy of sequence (-1: empty)', 'int', [-1, 255], '-1'),
  ]),
  command('sequence-delete', 'Orders', 'Delete the sequence', 'Deletes this order list; its patterns stay.', [context('sequence')]),
  command('sequence-set', 'Orders', 'Sequence settings...', 'Sets the name, first tempo and speed, and where it starts again.', [
    context('sequence'), field('name', 'Name', 'text?'), field('restart', 'Restart order (-1: none)', 'int?', [-1, 3999]),
    field('tempo', 'Tempo', 'number?', [1, 1000]), field('speed', 'Speed', 'int?', [1, 255]),
  ]),
  command('pattern-add', 'Pattern', 'Add a pattern...', 'Adds an empty pattern.', [
    field('rows', 'Rows', 'int', [1, 1024], '64'), field('name', 'Name', 'text'),
    field('at', 'Number (empty: behind the last)', 'int?', [0, 3999]),
  ]),
  command('pattern-delete', 'Pattern', 'Delete the pattern', 'Deletes this pattern; its number stays free.', [context('pattern')]),
  command('pattern-duplicate', 'Pattern', 'Duplicate the pattern', 'Adds a copy behind the last pattern.', [context('pattern')]),
  command('pattern-split', 'Pattern', 'Split here', 'Cuts the pattern in two at the cursor; every order of it is followed by the new one.', [
    context('pattern'), context('row'),
  ]),
  command('pattern-join', 'Pattern', 'Join with...', 'Puts another pattern under this one.', [
    context('pattern'), field('with', 'Pattern', 'int', [0, 3999], '1'),
  ]),
  command('pattern-resize', 'Pattern', 'Change the length...', 'Sets the number of rows. It asks first when notes would be lost.', [
    context('pattern'), field('rows', 'Rows', 'int', [1, 1024], '64'), field('where', 'Where', 'choice', null, 'end', 'end,start'),
  ]),
  command('pattern-set', 'Pattern', 'Pattern settings...', 'Sets the name, colour, rows per beat and measure, and swing.', [
    context('pattern'), field('name', 'Name', 'text?'), field('color', 'Colour', 'color?'),
    field('rowsPerBeat', "Rows per beat (0: the song's)", 'int?', [0, 1024]),
    field('rowsPerMeasure', "Rows per measure (0: the song's)", 'int?', [0, 1024]),
    field('swing', 'Swing, a weight per row', 'numbers?', [1, 100000000]),
  ]),
  command('patterns-renumber', 'Pattern', 'Renumber', 'Numbers the patterns in the order in which the song first plays them.', []),
  command('patterns-remove-unused', 'Pattern', 'Remove unused patterns', 'Deletes the patterns that no order names, and numbers the rest again.', []),
  command('channel-add', 'Channel', 'Add a channel...', 'Adds a channel.', [
    field('at', 'Number (empty: behind the last)', 'int?', [1, 127]), field('name', 'Name', 'text'),
  ]),
  command('channel-delete', 'Channel', 'Delete the channel', 'Deletes the channel and its cells.', [context('channel')]),
  command('channel-move', 'Channel', 'Move the channel...', 'Moves the channel; the lists of the block follow.', [
    context('channel'), field('to', 'New number', 'int', [1, 127], '1'),
  ]),
  command('channel-duplicate', 'Channel', 'Duplicate the channel', 'Adds a copy right behind it.', [context('channel')]),
  command('channel-set', 'Channel', 'Channel settings...', 'Sets the name, volume, pan, plugin and colour of the channel.', [
    context('channel'), field('name', 'Name', 'text?'), field('pan', 'Pan (128 is the middle)', 'int?', [0, 256]),
    field('volume', 'Volume', 'int?', [0, 64]), field('surround', 'Surround', 'bool?'), field('muted', 'Muted', 'bool?'),
    field('plugin', 'Plugin slot (0: none)', 'int?', [0, 250]), field('color', 'Colour', 'color?'),
  ]),
  command('instrument-add', 'Instrument', 'Add an instrument...', 'Adds an instrument that plays one sample on every key.', [
    field('name', 'Name', 'text'), field('sample', 'Sample (0: none)', 'int', [0, 3999], '0'),
    field('at', 'Number (empty: behind the last)', 'int?', [1, 255]),
  ]),
  command('instrument-delete', 'Instrument', 'Delete the instrument...', 'Empties the instrument.', [
    context('instrument'), field('withSamples', 'Also the samples that only it uses', 'bool', null, 'false'),
  ]),
  command('instrument-duplicate', 'Instrument', 'Duplicate the instrument', 'Adds a copy behind the last instrument.', [context('instrument')]),
  command('instrument-move', 'Instrument', 'Swap with number...', 'Swaps two instrument numbers, in the cells too.', [
    context('instrument'), field('to', 'Number', 'int', [1, 255], '1'),
  ]),
  command('instrument-set', 'Instrument', 'Instrument settings', 'Sets one value of the instrument; the panel shows them all.', [
    context('instrument'), field('field', 'Value', 'text', null, 'fadeout'), field('value', 'New value', 'text'),
  ]),
  command('map-set', 'Instrument', 'Map keys to a sample...', 'Sets what a range of keys plays.', [
    context('instrument'), field('from', 'From key', 'note', null, 'C-0'), field('to', 'To key', 'note', null, 'B-9'),
    field('sample', 'Sample (empty: as it is)', 'int?', [0, 3999]), field('note', 'Plays note (empty: the key itself)', 'text'),
  ]),
  command('map-transpose', 'Instrument', 'Transpose the map...', 'Moves the notes that the keys play.', [
    context('instrument'), field('steps', 'Semitones', 'int', [-119, 119], '12'), field('from', 'From key', 'note', null, 'C-0'),
    field('to', 'To key', 'note', null, 'B-9'),
  ]),
  command('envelope-set', 'Envelope', 'Write an envelope...', 'Sets a whole envelope as text.', [
    context('instrument'), field('envelope', 'Envelope', 'choice', null, 'volume', 'volume,pan,pitch,filter'),
    field('value', 'Text', 'lines', null, 'on (0:64 10:48 30:0)'),
  ]),
  command('envelope-point', 'Envelope', 'Change a point', 'Adds, moves or deletes a point; loop and sustain points follow.', [
    context('instrument'), field('envelope', 'Envelope', 'choice', null, 'volume', 'volume,pan,pitch,filter'),
    field('action', 'What', 'choice', null, 'add', 'add,move,delete'), field('point', 'Point', 'int', [0, 239], '0'),
    field('tick', 'Tick', 'int', [0, 65535], '0'), field('value', 'Value', 'int', [-32, 64], '0'),
  ]),
  command('envelope-shape', 'Envelope', 'Attack, decay, sustain, release...', 'Makes an envelope of a rise, a fall to a level, and a release.', [
    context('instrument'), field('envelope', 'Envelope', 'choice', null, 'volume', 'volume,pan,pitch,filter'),
    field('attack', 'Attack in ticks', 'int', [0, 5000], '2'), field('decay', 'Decay in ticks', 'int', [0, 5000], '20'),
    field('sustain', 'Level', 'int', [-32, 64], '40'), field('release', 'Release in ticks', 'int', [0, 5000], '40'),
  ]),
  command('modulate-to-instruments', 'Instrument', 'Use instruments', 'Turns a module that plays samples into one with an instrument per sample.', []),
  command('instrument-tuning', 'Tuning', 'Give the instrument a tuning...', 'Gives an instrument a tuning; 0 takes it away.', [
    context('instrument'), field('tuning', 'Tuning', 'int', [0, 255], '1'),
  ]),
  command('sample-add', 'Sample', 'Load a sample...', 'Adds a sample file of the project.', [
    field('path', 'File', 'path'), field('name', 'Name', 'text'), field('at', 'Number (empty: behind the last)', 'int?', [1, 3999]),
  ]),
  command('sample-replace', 'Sample', 'Replace the file...', 'Puts another file behind this sample and keeps its settings.', [
    context('sample'), field('path', 'File', 'path'),
  ]),
  command('sample-delete', 'Sample', 'Delete the sample', 'Empties this sample number.', [context('sample')]),
  command('sample-duplicate', 'Sample', 'Duplicate the sample', 'Adds a copy behind the last sample; the file is shared.', [context('sample')]),
  command('sample-move', 'Sample', 'Swap with number...', 'Swaps two sample numbers, in maps and cells too.', [
    context('sample'), field('to', 'Number', 'int', [1, 3999], '1'),
  ]),
  command('sample-set', 'Sample', 'Sample settings', 'Sets one value of the sample; the panel shows them all.', [
    context('sample'), field('field', 'Value', 'text', null, 'volume'), field('value', 'New value', 'text'),
  ]),
  command('loop-set', 'Sample', 'Set a loop...', 'Sets the loop or the sustain loop; an end of 0 takes it away.', [
    context('sample'), field('start', 'First frame', 'int', [0, 2147483647], '0'),
    field('end', 'Frame behind the last', 'int', [0, 2147483647], '0'), field('pingPong', 'Forth and back', 'bool', null, 'false'),
    field('sustain', 'While the key is down', 'bool', null, 'false'),
    field('firstWhole', 'The whole sample once first', 'bool', null, 'false'),
  ]),
  command('loop-find', 'Sample', 'Find a loop point...', 'Moves both ends of the loop to a place where they fit.', [
    context('sample'), field('within', 'Frames to search', 'int', [1, 2048], '512'),
    field('method', 'How', 'choice', null, 'match', 'match,zero'), field('sustain', 'The sustain loop', 'bool', null, 'false'),
  ]),
  command('cues-set', 'Sample', 'Cue points...', 'Sets up to nine places where a note can start.', [
    context('sample'), field('cues', 'Frames', 'ints', [0, 2147483647]),
  ]),
  command('slice', 'Sample', 'Slice...', 'Cuts the sample in parts.', [
    context('sample'), field('at', 'At frames', 'ints', [1, 2147483647]), field('parts', 'Or in equal parts', 'int', [2, 256], '8'),
    field('to', 'Into', 'choice', null, 'samples', 'samples,instruments,cues'),
  ]),
  command('opl-set', 'Sample', 'FM sound', 'Sets a value of an FM sound; the panel shows its operators.', [
    context('sample'), field('field', 'Value', 'text', null, 'feedback'), field('value', 'New value', 'text'),
  ]),
  command('crop', 'Sound', 'Crop', 'Keeps only the selected part.', [
    context('sample'), field('from', 'From frame', 'int', [0, 2147483647], '0'), field('to', 'To frame', 'int', [1, 2147483647], '1'),
  ]),
  command('cut-range', 'Sound', 'Cut out', 'Takes the selected part out.', [
    context('sample'), field('from', 'From frame', 'int', [0, 2147483647], '0'), field('to', 'To frame', 'int', [1, 2147483647], '1'),
  ]),
  command('silence', 'Sound', 'Silence', 'Makes the selected part silent.', [
    context('sample'), field('from', 'From frame', 'int', [0, 2147483647], '0'), field('to', 'To frame', 'int', [1, 2147483647], '1'),
  ]),
  command('fade', 'Sound', 'Fade...', 'Scales the selected part from one percentage to another.', [
    context('sample'), field('from', 'From frame', 'int', [0, 2147483647], '0'), field('to', 'To frame', 'int', [1, 2147483647], '1'),
    field('start', 'Percent at the start', 'number', [0, 1000], '100'), field('end', 'Percent at the end', 'number', [0, 1000], '0'),
  ]),
  command('amplify-sample', 'Sound', 'Amplify...', 'Scales a part, or the whole sample.', [
    context('sample'), field('percent', 'Percent', 'number', [0, 1000], '100'), field('from', 'From frame', 'int', [0, 2147483647], '0'),
    field('to', 'To frame (-1 is the end)', 'int', [-1, 2147483647], '-1'),
  ]),
  command('normalize-sample', 'Sound', 'Normalize', 'Makes the loudest value full scale.', [
    context('sample'), field('from', 'From frame', 'int', [0, 2147483647], '0'),
    field('to', 'To frame (-1 is the end)', 'int', [-1, 2147483647], '-1'),
  ]),
  command('reverse-sample', 'Sound', 'Reverse', 'Turns a part, or the whole sample, around.', [
    context('sample'), field('from', 'From frame', 'int', [0, 2147483647], '0'),
    field('to', 'To frame (-1 is the end)', 'int', [-1, 2147483647], '-1'),
  ]),
  command('invert', 'Sound', 'Invert', 'Turns the sign of the values around.', [
    context('sample'), field('from', 'From frame', 'int', [0, 2147483647], '0'),
    field('to', 'To frame (-1 is the end)', 'int', [-1, 2147483647], '-1'),
  ]),
  command('remove-dc', 'Sound', 'Remove the offset', 'Takes the mean of each side out.', [
    context('sample'), field('from', 'From frame', 'int', [0, 2147483647], '0'),
    field('to', 'To frame (-1 is the end)', 'int', [-1, 2147483647], '-1'),
  ]),
  command('mix-paste', 'Sound', 'Mix a file in...', 'Adds the sound of a file.', [
    context('sample'), field('at', 'At frame', 'int', [0, 2147483647], '0'), field('path', 'File', 'path'),
    field('percent', 'Percent', 'number', [0, 1000], '100'),
  ]),
  command('insert', 'Sound', 'Insert a file...', 'Puts the sound of a file in.', [
    context('sample'), field('at', 'At frame', 'int', [0, 2147483647], '0'), field('path', 'File', 'path'),
  ]),
  command('to-mono', 'Sound', 'Make mono...', 'Makes one channel.', [context('sample'), field('use', 'From', 'choice', null, 'mix', 'mix,left,right')]),
  command('to-stereo', 'Sound', 'Make stereo', 'Makes two equal channels.', [context('sample')]),
  command('to-8-bit', 'Sound', 'Make 8 bits...', 'Makes 8 bits of 16.', [
    context('sample'), field('dither', 'With dither', 'bool', null, 'false'), field('seed', 'Seed', 'int', [0, 2147483647], '1'),
  ]),
  command('to-16-bit', 'Sound', 'Make 16 bits', 'Makes 16 bits of 8.', [context('sample')]),
  command('resample', 'Sound', 'Resample...', 'Gives the sample another rate and the same pitch.', [
    context('sample'), field('rate', 'Rate in Hz', 'int', [1, 768000], '44100'),
  ]),
  command('crossfade-loop', 'Sound', 'Crossfade the loop...', 'Blends the end of the loop into what stands before its start.', [
    context('sample'), field('frames', 'Frames', 'int', [1, 2147483647], '256'), field('equalPower', 'Equal power', 'bool', null, 'true'),
    field('sustain', 'The sustain loop', 'bool', null, 'false'),
  ]),
  command('unroll-ping-pong', 'Sound', 'Unroll the ping-pong loop', 'Writes the way back out and makes the loop a forward one.', [
    context('sample'), field('sustain', 'The sustain loop', 'bool', null, 'false'),
  ]),
  command('draw', 'Sound', 'Draw', 'Writes the values that you draw in the wave.', [
    context('sample'), field('at', 'At frame', 'int', [0, 2147483647], '0'), field('values', 'Values', 'ints', [-32768, 32767]),
    field('side', 'Side (0 both, 1 left, 2 right)', 'int', [0, 2], '0'),
  ]),
  command('tuning-add', 'Tuning', 'Add a tuning...', 'Adds a scale: equal steps, ratios, or the text of a Scala file.', [
    field('name', 'Name', 'text'), field('type', 'Kind', 'choice', null, 'equal', 'equal,scala,ratios'),
    field('value', 'Scala text or ratios', 'lines'), field('notes', 'Notes in a group', 'int', [1, 1024], '12'),
    field('ratio', 'Ratio of a group', 'number', [1.0001, 1024], '2'),
  ]),
  command('tuning-set', 'Tuning', 'Change the tuning...', 'Sets the name, first note, fine steps or ratios.', [
    context('tuning'), field('name', 'Name', 'text?'), field('firstNote', 'First note (0 is C-5)', 'int?', [-32768, 32767]),
    field('fineSteps', 'Fine steps', 'int?', [0, 1000]), field('ratios', 'Ratios', 'text?'),
  ]),
  command('tuning-delete', 'Tuning', 'Delete the tuning', 'Deletes a tuning; instruments with a higher one follow.', [context('tuning')]),
  command('plugin-set', 'Plugins', 'Plugin slot...', 'Sets what a slot holds and where its sound goes.', [
    context('slot'), field('id', 'Id (8 and 8 hex digits)', 'text?'), field('name', 'Name', 'text?'), field('library', 'Library', 'text?'),
    field('mix', 'Mix mode', 'int?', [0, 255]), field('gain', 'Gain times ten', 'int?', [0, 255]),
    field('dry', 'Dry part', 'number?', [0, 1]), field('to', 'To slot (0: the master)', 'int?', [0, 250]),
    field('routing', 'Switches', 'text?'), field('program', 'Preset', 'int?', [0, 999999999]),
  ]),
  command('plugin-parameter', 'Plugins', 'Set a parameter...', 'Sets a parameter of the plugin.', [
    context('slot'), field('index', 'Parameter', 'int', [0, 255], '0'), field('value', 'Value (0 to 1)', 'number', [0, 1], '0'),
  ]),
  command('plugin-state', 'Plugins', "Set the plugin's data...", "Sets the plugin's own data, as base64.", [
    context('slot'), field('base64', 'Data', 'lines'),
  ]),
  command('plugin-delete', 'Plugins', 'Empty the slot', 'Empties the slot; what names it lets go.', [context('slot')]),
  command('plugin-move', 'Plugins', 'Swap with slot...', 'Swaps two slots, and what names them.', [
    context('slot'), field('to', 'Slot', 'int', [1, 250], '1'),
  ]),
  command('song-set', 'Song', 'Song settings', 'Sets one value of the song; the panel shows them all.', [
    field('key', 'Value', 'text', null, 'tempo'), field('value', 'New value', 'text'),
  ]),
  command('profile-set', 'Song', 'Play as another program...', 'Gives the module the rules of another program.', [
    field('profile', 'Program', 'text', null, 'openmpt'),
  ]),
  command('quirk-set', 'Song', 'Switch a behaviour...', 'Switches one behaviour on or off.', [
    field('quirk', 'Behaviour', 'text'), field('on', 'On', 'bool', null, 'true'),
  ]),
  command('message-set', 'Song', 'Edit the message...', 'Sets the song message.', [field('text', 'Message', 'lines', [0, 65535])]),
  command('macro-set', 'Song', 'Set a MIDI macro...', 'Sets a macro of the Z effects; an empty value puts the usual one back.', [
    field('macro', 'Macro (sfx 0, zxx 80, start)', 'text', null, 'sfx 0'), field('value', 'Text', 'text'),
  ]),
  command('convert-format', 'Song', 'Change the format...', 'Makes the module one of another format, and says first what is lost.', [
    field('to', 'Format', 'choice', null, 'it', 'mod,s3m,xm,it,mptm'),
  ]),
  command('clean-up', 'Song', 'Clean up...', 'Takes out what the song does not use, and shows it first.', [
    field('samples', 'Samples', 'bool', null, 'true'), field('instruments', 'Instruments', 'bool', null, 'true'),
    field('patterns', 'Patterns', 'bool', null, 'true'), field('orders', 'Orders behind the end', 'bool', null, 'true'),
  ]),
  command('fix', 'Song', 'Repair this', 'Repairs the problem that a message names.', [
    field('code', 'Message', 'text', null, 'AMP7000'), field('line', 'Line (-1: all)', 'int', [-1, 2147483647], '-1'),
  ]),
]);

/** The values of a thing in a side panel, and the command that changes one of them. */
export const PANELS = Object.freeze([
  panel('song', 'song-set', '', true, [
    field('title', 'Title', 'text'), field('artist', 'Artist', 'text'), field('tempo', 'Tempo', 'number', [1, 1000], '125'),
    field('speed', 'Speed (ticks per row)', 'int', [1, 255], '6'), field('volume', 'Global volume', 'int', [0, 256], '256'),
    field('sample-gain', 'Gain of the samples', 'int', [0, 2000], '48'),
    field('synth-gain', 'Gain of the plugins', 'int', [0, 2000], '48'), field('separation', 'Stereo width', 'int', [0, 128], '128'),
    field('rows-per-beat', 'Rows per beat', 'int', [0, 1024], '4'), field('rows-per-measure', 'Rows per measure', 'int', [0, 1024], '16'),
    field('tempo-mode', 'How a tick is made', 'choice', null, 'classic', 'classic,alternative,modern'),
    field('mix-levels', 'Mix levels', 'choice', null, 'compatible', 'original,rc1,rc2,rc3,compatible,compatible-ft2'),
    field('resampling', 'How samples are read', 'choice', null, 'default', 'default,nearest,linear,cubic,sinc8,sinc8-low-pass,amiga'),
    field('swing', 'Swing, a weight per row', 'text'), field('pitch-wheel', 'Bend range', 'int', [0, 255], '0'),
    field('linear-slides', 'Slides in equal steps', 'bool', null, 'true'),
    field('pitch-law', 'What a pitch is', 'choice', null, 'it-linear', 'amiga,ft2-amiga,ft2-linear,st3,it-linear,it-amiga,hertz'),
    field('ramp', 'How volumes glide', 'choice', null, 'standard', 'standard,ft2,none'),
    field('amiga-limits', 'Pitch as on an Amiga', 'bool', null, 'false'),
    field('fast-volume-slides', 'Volume slides on the first tick', 'bool', null, 'false'),
    field('old-effects', 'First effects of Impulse Tracker', 'bool', null, 'false'),
    field('compatible-gxx', 'G has its own memory', 'bool', null, 'false'),
    field('extended-filter', 'Filter up to 20 kHz', 'bool', null, 'false'),
    field('vblank', 'F sets only the speed', 'bool', null, 'false'), field('instruments', 'Cells name instruments', 'bool', null, 'false'),
    field('silent-notes', 'Silent notes keep playing', 'bool', null, 'false'), field('stereo', 'Stereo', 'bool', null, 'true'),
  ]),
  panel('channel', 'channel-set', 'channel', false, [
    field('name', 'Name', 'text'), field('volume', 'Volume', 'int', [0, 64], '64'), field('pan', 'Pan', 'int', [0, 256], '128'),
    field('surround', 'Surround', 'bool', null, 'false'), field('muted', 'Muted', 'bool', null, 'false'),
    field('plugin', 'Plugin slot', 'int', [0, 250], '0'), field('color', 'Colour', 'color'),
  ]),
  panel('pattern', 'pattern-set', 'pattern', false, [
    field('name', 'Name', 'text'), field('color', 'Colour', 'color'),
    field('rowsPerBeat', "Rows per beat (0: the song's)", 'int', [0, 1024], '0'),
    field('rowsPerMeasure', "Rows per measure (0: the song's)", 'int', [0, 1024], '0'),
    field('swing', 'Swing, a weight per row', 'numbers', [1, 100000000]),
  ]),
  panel('sequence', 'sequence-set', 'sequence', false, [
    field('name', 'Name', 'text'), field('tempo', 'First tempo', 'number', [1, 1000], '125'),
    field('speed', 'First speed', 'int', [1, 255], '6'), field('restart', 'Restart order (-1: none)', 'int', [-1, 3999], '-1'),
  ]),
  panel('instrument', 'instrument-set', 'instrument', true, [
    field('name', 'Name', 'text'), field('nna', 'The next note', 'choice', null, 'cut', 'cut,continue,off,fade'),
    field('dct', 'The same note is', 'choice', null, 'none', 'none,note,sample,instrument,plugin'),
    field('dca', 'Then the older one', 'choice', null, 'cut', 'cut,off,fade'), field('fadeout', 'Fade-out', 'int', [0, 65535], '0'),
    field('volume', 'Volume', 'int', [0, 128], '128'), field('pan', "Pan (empty: the sample's)", 'int?', [0, 256]),
    field('cutoff', 'Filter cutoff (empty: none)', 'int?', [0, 127]),
    field('resonance', 'Filter resonance (empty: none)', 'int?', [0, 127]),
    field('filter', 'Filter', 'choice', null, 'unchanged', 'unchanged,low-pass,high-pass'),
    field('random-volume', 'Random volume', 'int', [0, 100], '0'), field('random-pan', 'Random pan', 'int', [0, 64], '0'),
    field('random-cutoff', 'Random cutoff', 'int', [0, 64], '0'), field('random-resonance', 'Random resonance', 'int', [0, 64], '0'),
    field('pitch-pan', 'Pan follows the key', 'int', [-32, 32], '0'), field('center', 'From key', 'note', null, 'C-5'),
    field('ramp', 'Attack in 1/100000 s', 'int', [0, 65535], '0'),
    field('resampling', 'How samples are read', 'choice', null, 'default', 'default,nearest,linear,cubic,sinc8,sinc8-low-pass,amiga'),
    field('tuning', 'Tuning (empty: none)', 'int?', [1, 255]),
    field('lock-tempo', 'Pitch right at tempo (0: off)', 'number', [0, 1000], '0'),
    field('plugin', 'Plugin slot (0: none)', 'int', [0, 250], '0'),
    field('velocity', 'Plugin velocity from', 'choice', null, 'channel-volume', 'channel-volume,note-volume'),
    field('plugin-volume', 'Volume of the plugin', 'choice', null, 'midi', 'midi,dry-wet,ignore,custom'),
    field('midi-channel', "MIDI channel (0: none, 17: the pattern's)", 'int', [0, 17], '0'),
    field('midi-program', 'MIDI program (0: none)', 'int', [0, 128], '0'),
    field('midi-bank', 'MIDI bank (0: none)', 'int', [0, 16384], '0'), field('midi-bend', 'Bend range', 'int', [-128, 127], '2'),
  ]),
  panel('sample', 'sample-set', 'sample', true, [
    field('name', 'Name', 'text'), field('rate', 'Rate of C-5 in Hz', 'int', [1, 768000], '8363'),
    field('transpose', 'Semitones up', 'int', [-128, 127], '0'), field('finetune', 'Fine tune', 'int', [-128, 127], '0'),
    field('volume', 'Volume', 'int', [0, 64], '64'), field('global', 'Volume on top', 'int', [0, 64], '64'),
    field('pan', "Pan (empty: the channel's)", 'int?', [0, 256]), field('vibrato-speed', 'Vibrato speed', 'int', [0, 255], '0'),
    field('vibrato-depth', 'Vibrato depth', 'int', [0, 255], '0'), field('vibrato-sweep', 'Vibrato sweep', 'int', [0, 255], '0'),
    field('vibrato-wave', 'Vibrato wave', 'choice', null, 'sine', 'sine,ramp-down,square,random,ramp-up'),
    field('stored', 'Packed in a file as', 'choice', null, 'raw', 'raw,delta,it214,it215,adpcm,vorbis'),
  ]),
  panel('plugin', 'plugin-set', 'slot', false, [
    field('name', 'Name', 'text'), field('library', 'Library', 'text'), field('mix', 'Mix mode', 'int', [0, 255], '0'),
    field('gain', 'Gain times ten', 'int', [0, 255], '10'), field('dry', 'Dry part', 'number', [0, 1], '0'),
    field('to', 'To slot (0: the master)', 'int', [0, 250], '0'), field('program', 'Preset', 'int', [0, 999999999], '0'),
  ]),
  panel('tuning', 'tuning-set', 'tuning', false, [
    field('name', 'Name', 'text'), field('firstNote', 'First note (0 is C-5)', 'int', [-32768, 32767], '0'),
    field('fineSteps', 'Fine steps', 'int', [0, 1000], '0'), field('ratios', 'Ratios', 'text'),
  ]),
]);

export const commandOf = (op) => COMMANDS.find((c) => c.op === op) ?? null;
export const panelOf = (place) => PANELS.find((p) => p.place === place);
