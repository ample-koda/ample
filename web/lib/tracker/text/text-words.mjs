// The twin of src/Ample.Tracker/Text/TextWords.cs: the same names, the same order of work, the same bits.

// A word that a tracker text knows, where it can stand, and what it does.
export class TextWord {
  // The statement it stands in; empty for a word that starts one.
  place = null;
  // The word.
  name = null;
  // What comes after it.
  form = null;
  // One sentence for a person.
  help = null;

  // Makes it.
  constructor(place, name, form, help) {
    this.place = place;
    this.name = name;
    this.form = form;
    this.help = help;
  }
}

// Every word of the text form: one table for the parser, the formatter, the colours, the completion and the help.
export const TextWords = {
  // The formats, by number.
  Formats: ['mod', 's3m', 'xm', 'it', 'mptm'],
  // The laws of pitch, by number.
  Pitches: ['amiga', 'ft2-amiga', 'ft2-linear', 'st3', 'it-linear', 'it-amiga', 'hertz'],
  // The ways a tempo makes ticks, by number.
  Tempos: ['classic', 'alternative', 'modern'],
  // The mix levels, by number.
  Mixes: ['original', 'rc1', 'rc2', 'rc3', 'compatible', 'compatible-ft2'],
  // The ways a sample is read, by number.
  Resamplings: ['default', 'nearest', 'linear', 'cubic', 'sinc8', 'sinc8-low-pass', 'amiga'],
  // The ways a volume glides, by number.
  Ramps: ['standard', 'ft2', 'none'],
  // What a new note does to the one before it, by number.
  NewNotes: ['cut', 'continue', 'off', 'fade'],
  // Which notes count as the same, by number.
  Checks: ['none', 'note', 'sample', 'instrument', 'plugin'],
  // What happens to a note that is the same, by number.
  Actions: ['cut', 'off', 'fade'],
  // Where velocity comes from, by number.
  Velocities: ['channel-volume', 'note-volume'],
  // What volume does to a plugin, by number.
  PluginVolumes: ['midi', 'dry-wet', 'ignore', 'custom'],
  // The waves of the vibrato of a sample, by number.
  Waves: ['sine', 'ramp-down', 'square', 'random', 'ramp-up'],
  // How a file packs a sample, by number.
  Storages: ['raw', 'delta', 'it214', 'it215', 'adpcm', 'vorbis'],
  // The places of kept parts, by number.
  Places: ['header', 'instruments', 'song', 'container', 'end', 'orders', 'reserved'],
  // The kinds of tunings, by number.
  Tunings: ['general', 'group-geometric', 'geometric'],
  // The global macros, by number.
  Globals: ['start', 'stop', 'tick', 'note-on', 'note-off', 'volume', 'pan', 'bank', 'program'],
  // The bits of the routing of a plugin, from the lowest.
  Routings: ['master', 'bypass', 'wet', 'expand', 'auto-suspend'],
  // The flags of a song.
  Flags: ['stereo', 'linear-slides', 'amiga-limits', 'fast-volume-slides', 'old-effects', 'compatible-gxx', 'extended-filter', 'vblank',
    'instruments', 'silent-notes'],
  // The words that set a value of the whole song.
  SongKeys: ['speed', 'tempo', 'volume', 'mix', 'sample-gain', 'synth-gain', 'separation', 'rows-per-beat', 'rows-per-measure',
    'tempo-mode', 'mix-levels', 'resampling', 'swing', 'highlight', 'pitch-wheel', 'pitch-law', 'ramp'],
  // The words that start a statement and no value of the song.
  Statements: ['tracker', 'title', 'artist', 'made-with', 'origin', 'format', 'profile', 'flags', 'message', 'channel', 'sample',
    'instrument', 'pattern', 'sequence', 'tuning', 'plugin', 'macros', 'midi-map', 'history', 'chunk', 'raw-periods'],
  // Everything that can be written, with its help.
  All: [new TextWord('', 'tracker', '1', 'The version of this text; it is always the first line.'), new TextWord('', 'title', '"text"',
    'The title of the song.'), new TextWord('', 'artist', '"text"', 'Who made the song.'), new TextWord('', 'made-with',
    '"text" saved-with "text"', 'The program that made the module, and the one that saved it last.'), new TextWord('', 'origin',
    '"file" sha256=...', 'The file this text came from. Only to know; nothing is read from it.'), new TextWord('', 'format',
    'mod | s3m | xm | it | mptm', 'The family whose rules and effect letters hold.'), new TextWord('', 'profile', 'name +quirk -quirk',
    'The program whose playing is copied, with behaviours switched on or off.'), new TextWord('', 'speed', '1 to 255',
    'Ticks per row.'), new TextWord('', 'tempo', '1 to 1000', 'The tempo. In the classic mode a tick is 2.5 seconds divided by it.'),
    new TextWord('', 'volume', '0 to 256', 'The global volume the song starts with.'), new TextWord('', 'mix', '0 to 2000',
    'The gain of the samples; 48 is usual.'), new TextWord('', 'sample-gain', '0 to 2000', 'The same as mix.'), new TextWord('',
    'synth-gain', '0 to 2000', 'The gain of the plugins; 48 is usual.'), new TextWord('', 'separation', '0 to 128',
    'How far left and right are apart; 0 is mono.'), new TextWord('', 'rows-per-beat', '0 to 1024',
    'Rows of a beat, for the colours and the modern tempo mode.'), new TextWord('', 'rows-per-measure', '0 to 1024',
    'Rows of a measure, for the colours.'), new TextWord('', 'highlight', 'beat/measure', 'Rows per beat and rows per measure in one.'),
    new TextWord('', 'tempo-mode', 'classic | alternative | modern', 'How speed and tempo make the length of a tick.'), new TextWord('',
    'mix-levels', 'original | rc1 | rc2 | rc3 | compatible | compatible-ft2', 'How loud and how wide voices add up.'), new TextWord('',
    'resampling', 'default | nearest | linear | cubic | sinc8 | sinc8-low-pass | amiga', 'How samples are read between their frames.'),
    new TextWord('', 'swing', 'weight,weight,...', 'The length of each row of a beat; 16777216 is even.'), new TextWord('',
    'pitch-wheel', '0 to 255', 'The bend range that the head of an IT file gives.'), new TextWord('', 'pitch-law',
    'amiga | ft2-amiga | ft2-linear | st3 | it-linear | it-amiga | hertz', 'What a pitch is and how slides move it.'), new TextWord('',
    'ramp', 'standard | ft2 | none', 'How fast volumes glide to a new value.'), new TextWord('', 'flags', 'name no-name ...',
    'Switches of the song; no- in front switches one off.'), new TextWord('', 'message', '{ | lines }',
    'The message of the song; every line starts with a bar.'), new TextWord('', 'channel', 'number "name" ...',
    'A channel: its name, pan, volume and plugin.'), new TextWord('', 'sample', 'number "name" file "path" ...',
    'A sound: a WAV file, an FM patch, or nothing.'), new TextWord('', 'instrument', 'number "name" { }',
    'How samples are played: note map, envelopes, fade, filter, plugin.'), new TextWord('', 'pattern', 'number "name" rows 64 { }',
    'A grid of notes. Rows without notes can be left out.'), new TextWord('', 'sequence', 'number "name" { orders }',
    'The order in which patterns play. + is passed over, - ends the song.'), new TextWord('', 'tuning',
    'number "name" type ... { ratios }', 'A scale for instruments.'), new TextWord('', 'plugin', 'slot "name" { }',
    'An effect or instrument that channels, instruments or the master use.'), new TextWord('', 'macros', '{ }',
    'MIDI macros for the Z and S F effects; only those that differ from the usual ones.'), new TextWord('', 'midi-map', '{ base64 }',
    'The MIDI map of an MPTM file, as it was.'), new TextWord('', 'history', '{ | lines }', 'When the module was edited.'),
    new TextWord('', 'chunk', '"id" at place { base64 }', 'A part of a file that is kept and not played.'), new TextWord('',
    'raw-periods', 'pattern { row:channel=value }', 'Periods of a MOD that are no notes.'), new TextWord('made-with', 'saved-with',
    '"text"', 'The program that saved the module last.'), new TextWord('origin', 'sha256', '=64 hex digits',
    'The fingerprint of the file.'), new TextWord('origin', 'bytes', 'number', 'The length of the file.'), new TextWord('origin',
    'dialect', '"text"', 'What the reader took the file for.'), new TextWord('origin', 'edited', '',
    'The text is not what the file was any more.'), new TextWord('channel', 'pan', '0 to 256 | surround',
    'Where the channel stands: 0 is left, 128 the middle, 256 right.'), new TextWord('channel', 'surround', '',
    'Behind the listener: the right side is turned over.'), new TextWord('channel', 'volume', '0 to 64', 'The volume of the channel.'),
    new TextWord('channel', 'muted', '', 'The channel starts silent.'), new TextWord('channel', 'plugin', 'slot',
    'The plugin that the channel goes through.'), new TextWord('channel', 'color', '#RRGGBB', 'The colour of the channel.'),
    new TextWord('channel', 's3m-type', '0 to 255', 'The channel byte of an S3M file.'), new TextWord('sample', 'file', '"path"',
    'The WAV file, relative to this text.'), new TextWord('sample', 'sha256', '=64 hex digits',
    'The fingerprint of the sound in the file: it is refused when it changed.'), new TextWord('sample', 'file-name', '"text"',
    'The file name that the module had for it.'), new TextWord('sample', 'name', '"text"', 'The same as file-name.'),
    new TextWord('sample', 'opl', '12 or 24 hex bytes', 'A sound for the FM chip.'), new TextWord('sample', 'external', '"path"',
    'A file outside the module. It is only named, never opened.'), new TextWord('sample', 'empty', '', 'A number with only a name.'),
    new TextWord('sample', 'missing', '', 'The sound could not be read from the module.'), new TextWord('sample', 'stereo', '',
    'Two channels, for a sound that is missing.'), new TextWord('sample', 'bits', '8 | 16', 'The bits of the sound.'),
    new TextWord('sample', 'rate', 'Hz', 'The rate at which C-5 plays the sound as it is.'), new TextWord('sample', 'transpose',
    '-128 to 127', 'Semitones up (XM).'), new TextWord('sample', 'finetune', '-128 to 127',
    'Fine tune: eighths of a semitone in MOD, 128ths in XM.'), new TextWord('sample', 'volume', '0 to 64',
    'The volume a note starts with.'), new TextWord('sample', 'global', '0 to 64', 'A volume on top of that.'), new TextWord('sample',
    'pan', '0 to 256', 'Where a note of this sample stands.'), new TextWord('sample', 'loop', 'from..to',
    'The frames that repeat; the last number is the first frame behind the loop.'), new TextWord('sample', 'sustain', 'from..to',
    'The frames that repeat while the key is down.'), new TextWord('sample', 'ping-pong', '', 'The loop goes forth and back.'),
    new TextWord('sample', 'first-whole', '', 'The whole sample plays once before the loop starts (ProTracker).'),
    new TextWord('sample', 'vibrato', 'speed 5 depth 6 sweep 30 wave sine', 'A vibrato that the sample has by itself.'),
    new TextWord('sample', 'speed', '0 to 255', 'The speed of the vibrato.'), new TextWord('sample', 'depth', '0 to 255',
    'The depth of the vibrato.'), new TextWord('sample', 'sweep', '0 to 255', 'How fast the vibrato comes in.'), new TextWord('sample',
    'wave', 'sine | ramp-down | square | random | ramp-up', 'The wave of the vibrato.'), new TextWord('sample', 'cues', 'frames',
    'Up to nine places where a note can start.'), new TextWord('sample', 'stored', 'raw | delta | it214 | it215 | adpcm | vorbis',
    'How the module packed it; only an export looks at it.'), new TextWord('sample', 'unsigned', '', 'Stored without a sign.'),
    new TextWord('sample', 'big-endian', '', 'Stored with the high byte first.'), new TextWord('instrument', 'map', 'C-0..B-9 = sample',
    'Which sample the keys play; note or transpose changes the pitch.'), new TextWord('instrument', 'note', 'C-5',
    'The note that the keys play.'), new TextWord('instrument', 'transpose', 'semitones', 'How much higher the keys play.'),
    new TextWord('instrument', 'volume-envelope', 'on { tick:value }', 'The volume over time, 0 to 64.'), new TextWord('instrument',
    'pan-envelope', 'on { tick:value }', 'The pan over time, -32 to 32.'), new TextWord('instrument', 'pitch-envelope',
    'on { tick:value }', 'The pitch over time, -32 to 32 half semitones.'), new TextWord('instrument', 'filter-envelope',
    'on { tick:value }', 'The filter over time, -32 to 32.'), new TextWord('instrument', 'on', '', 'The envelope works.'),
    new TextWord('instrument', 'carry', '', 'A new note goes on in the envelope where the last one was.'), new TextWord('instrument',
    'loop', 'from..to', 'The points that repeat, counted from 0.'), new TextWord('instrument', 'sustain', 'from..to',
    'The points that repeat while the key is down.'), new TextWord('instrument', 'release', 'point',
    'The point where the release starts.'), new TextWord('instrument', 'nna', 'cut | continue | off | fade',
    'What the next note does to this one.'), new TextWord('instrument', 'dct', 'none | note | sample | instrument | plugin',
    'Which older notes count as the same.'), new TextWord('instrument', 'dca', 'cut | off | fade',
    'What happens to an older note that is the same.'), new TextWord('instrument', 'fadeout', '0 to 65535',
    'How fast a released note fades: out of 32768 per tick.'), new TextWord('instrument', 'volume', '0 to 128',
    'The volume of the instrument.'), new TextWord('instrument', 'pan', '0 to 256', 'Where its notes stand.'),
    new TextWord('instrument', 'filter', 'cutoff 0 to 127 resonance 0 to 127', 'The filter a note starts with.'),
    new TextWord('instrument', 'cutoff', '0 to 127', 'The cutoff of the filter.'), new TextWord('instrument', 'resonance', '0 to 127',
    'The resonance of the filter.'), new TextWord('instrument', 'low-pass', '', 'The filter lets low sound through.'),
    new TextWord('instrument', 'high-pass', '', 'The filter lets high sound through.'), new TextWord('instrument', 'random',
    'volume 0 to 100 pan 0 to 64', 'How much every note differs.'), new TextWord('instrument', 'pitch-pan', '-32 to 32',
    'How far the pan follows the key.'), new TextWord('instrument', 'center', 'C-5', 'The key that stays in place.'),
    new TextWord('instrument', 'plugin', 'slot', 'The plugin that plays this instrument.'), new TextWord('instrument', 'velocity',
    'channel-volume | note-volume', 'What the plugin takes as velocity.'), new TextWord('instrument', 'plugin-volume',
    'midi | dry-wet | ignore | custom', 'What volume does to the plugin.'), new TextWord('instrument', 'midi',
    'channel 1 program 1 bank 1 bend 2', 'The MIDI settings.'), new TextWord('instrument', 'channel', '0 to 17',
    'The MIDI channel; 17 is the channel of the pattern.'), new TextWord('instrument', 'program', '0 to 128', 'The MIDI program.'),
    new TextWord('instrument', 'bank', '0 to 16384', 'The MIDI bank.'), new TextWord('instrument', 'bend', '-128 to 127',
    'The semitones of a full bend.'), new TextWord('instrument', 'ramp', '0 to 65535',
    'The attack in 1/100000 second; 0 is the song\'s.'), new TextWord('instrument', 'resampling',
    'default | nearest | linear | cubic | sinc8 | sinc8-low-pass | amiga', 'How its samples are read.'), new TextWord('instrument',
    'tuning', 'number', 'The scale it plays in.'), new TextWord('instrument', 'lock-tempo', 'tempo',
    'The tempo at which its pitch is right; pitch then follows the tempo.'), new TextWord('instrument', 'file-name', '"text"',
    'The file name that the module had for it.'), new TextWord('instrument', 'xm-type', '0 to 255', 'The type byte of an XM file.'),
    new TextWord('pattern', 'rows', '1 to 1024', 'How many rows it has.'), new TextWord('pattern', 'color', '#RRGGBB',
    'The colour of the pattern.'), new TextWord('pattern', 'rows-per-beat', '0 to 1024', 'Rows of a beat in this pattern.'),
    new TextWord('pattern', 'rows-per-measure', '0 to 1024', 'Rows of a measure in this pattern.'), new TextWord('pattern', 'swing',
    'weight,weight,...', 'The length of each row of a beat in this pattern.'), new TextWord('pattern', 'absent', '',
    'The module has no such pattern; it plays as empty rows.'), new TextWord('sequence', 'restart', 'order',
    'Where the song goes on after its end.'), new TextWord('sequence', 'tempo', '1 to 1000', 'The tempo this sequence starts with.'),
    new TextWord('sequence', 'speed', '1 to 255', 'The speed this sequence starts with.'), new TextWord('tuning', 'type',
    'general | group-geometric | geometric', 'How the ratios go on outside the list.'), new TextWord('tuning', 'first', 'note',
    'The note of the first ratio; 0 is C-5.'), new TextWord('tuning', 'group', 'notes', 'How many notes a group has.'),
    new TextWord('tuning', 'ratio', 'number', 'The ratio between two groups; 2 is an octave.'), new TextWord('tuning', 'fine', 'steps',
    'Fine steps between two notes.'), new TextWord('tuning', 'name', 'number "text"',
    'The name of a note that has no ratio in the list.'), new TextWord('plugin', 'id', '8 and 8 hex digits',
    'The two numbers that name the plugin in a module.'), new TextWord('plugin', 'library', '"text"',
    'The name of the plugin\'s file.'), new TextWord('plugin', 'to', 'master | slot', 'Where its sound goes.'), new TextWord('plugin',
    'mix', '0 to 255', 'How its sound joins the rest.'), new TextWord('plugin', 'gain', '0 to 255', 'Its gain times ten.'),
    new TextWord('plugin', 'routing', 'master bypass wet expand auto-suspend', 'Its switches.'), new TextWord('plugin', 'dry', '0 to 1',
    'The part of the sound that passes it by.'), new TextWord('plugin', 'program', 'number', 'Its preset, from 0.'),
    new TextWord('plugin', 'reserved', 'hex', 'Spare bytes of the slot.'), new TextWord('plugin', 'values', 'numbers',
    'The parameters of a built-in effect, 0 to 1.'), new TextWord('plugin', 'data', '{ base64 } | file "path"',
    'The plugin\'s own data.'), new TextWord('plugin', 'file', '"path"', 'The data stands in a file.'), new TextWord('macros', 'global',
    'start | stop | tick | note-on | note-off | volume | pan | bank | program "text"', 'What is sent at that moment.'),
    new TextWord('macros', 'sfx', '0 to F "text"', 'The macro that S F selects for Z 00 to Z 7F.'), new TextWord('macros', 'zxx',
    '80 to FF "text"', 'The macro of one value of Z.'), new TextWord('chunk', 'at',
    'header | instruments | song | container | end | orders | reserved', 'Where the part stood.'), new TextWord('chunk', 'order',
    'number', 'Its place among the others there.'), new TextWord('chunk', 'file', '"path"', 'The part stands in a file.')],
  // What the flags do, in the order of the flags.
  FlagHelps: ['Left and right are apart.', 'Slides move the pitch in equal steps, not in periods.',
    'The pitch stays in the three octaves of an Amiga.', 'Volume slides move on the first tick too (ScreamTracker 3.00).',
    'The effects of the first versions of Impulse Tracker.', 'G has a memory of its own.', 'The filter goes up to 20 kHz.',
    'F sets only the speed.', 'The numbers in the cells are instruments, not samples.', 'Silent notes keep playing.'],
};

// The help of a word in a statement; null when it is not known there.
export function textWordsFind(place, name) {
  for (const w of TextWords.All) {
    if (w.place === place && w.name === name) return w;
  }

  return null;
}

// Whether a word sets a value of the whole song.
export function textWordsIsSongKey(word) { return TextWords.SongKeys.indexOf(word) >= 0; }

// Whether a word starts a statement.
export function textWordsIsStatement(word) { return TextWords.Statements.indexOf(word) >= 0 || textWordsIsSongKey(word); }

// The word of a list that a mistyped one most likely stands for; empty when none is near.
export function textWordsNear(word, words) {
  let best = '';
  let least = word.length < 4 ? 2 : 3;
  for (const w of words) {
    let far = textWordsDistance(word, w, least);
    if (far >= least) continue;
    least = far;
    best = w;
  }

  return best;
}

// How many letters differ, are too many or are missing; most when it is more.
export function textWordsDistance(a, b, most) {
  if (Math.abs(a.length - b.length) >= most) return most;
  let row = new Int32Array(b.length + 1);
  for (let j = 0; j <= b.length; j++) row[j] = j;
  for (let i = 1; i <= a.length; i++) {
    let corner = row[0];
    row[0] = i;
    for (let j = 1; j <= b.length; j++) {
      let up = row[j];
      row[j] = Math.min(Math.min(up, row[j - 1]) + 1, corner + (a[i - 1] === b[j - 1] ? 0 : 1));
      corner = up;
    }
  }

  return Math.min(row[b.length], most);
}
