// Songs around one tracker block whose tempo and meter change, for the vectors of tools/gen-tracker-tempo-vectors.mjs, for the node tests and for the browser: all play the
// same text, so what the browser makes is held against what the CLI built of exactly that song.
import { createHash } from 'node:crypto';

/** A tempo at bar 2, a ramp from bar 3 to bar 4 and bars of 7/8 from bar 4 on. */
export const CHANGES = 'tempo 151.3 at 2  tempo 90 at 3 over 1  meter 7/8 at 4';
/** Frames of one hash. */
export const PIECE = 4096;

const NOTES = 'midi-clip c {\n  notes "1:0:1:60:100 1:2.5:1.5:67:80 2:1:2:64:90;pitchcurve=auto(0:0,1:200,2:-100) 3:3.5:0.5:62:100 3:3.5:0.5:55:70 '
  + '4:2:1.5:67:80 5:0:3.5:55:110;pan=40 6:0.333333:1:72:90"\n}\n\n';
/** name: { file, place, lines, clip, changes, bars }; bars: how many the block has. */
const CASES = {
  'tempo song': { lines: 'tempo song\nend loop' },
  'tempo song, from bar 3': { place: 'at 3 for 4', lines: 'tempo song\nend loop', bars: 4 },
  'varispeed': { lines: 'tempo song\nvarispeed on\nspeed 110 %\nend loop' },
  'its own tempo': { file: 'two', lines: 'end loop' },
  'placements restart': { place: 'at 1 for 2, 3 for 1, 4 for 2, 7 for 1', lines: 'tempo song\nend loop\nplacements restart', bars: 7 },
  'placements restart, varispeed': { place: 'at 2 for 1, 4 for 1, 6 for 2', lines: 'tempo song\nvarispeed on\nend loop\nplacements restart', bars: 6 },
  'placements that go on': { place: 'at 2 for 1, 4 for 2', lines: 'tempo song\nend loop', bars: 4 },
  'curves': { file: 'two', lines: 'tempo song\nend loop\ngain auto(1:0, 2.5:-12, 5:3)\npitch lfo(4, -1, 1)\nchannel 1 {\n  pan env(1, 2, 1, 2, -40, 60)\n}' },
  'notes of a clip': { file: 'two', clip: true, lines: 'tempo song\nplay both\nend loop' },
  'notes of a clip, placements restart': { file: 'two', clip: true, place: 'at 1 for 2, 3 for 1, 4 for 2', lines: 'tempo song\nplay notes\nplacements restart', bars: 5 },
  'ticks openmpt': { lines: 'tempo song\nticks openmpt\nend loop' },
  'ticks openmpt, placements restart': { place: 'at 1 for 2, 3 for 1, 4 for 2', lines: 'tempo song\nticks openmpt\nvarispeed on\nend loop\nplacements restart', bars: 5 },
  'one tempo': { file: 'two', changes: '', clip: true, lines: 'tempo song\nplay both\nend loop\ngain auto(1:0, 2.5:-12, 5:3)' },
};

/** Every case with its song: { name, song, file, bars, clip, changes }. folder: where the project has the fixtures; marks: whether the notes have a pan and a curve. */
export const tempoSongs = (folder = 'trackers', marks = true) => Object.entries(CASES).map(([name, { file = 'seven', place = 'at 1 for 6', lines, clip = false, changes = CHANGES, bars = 6 }]) => {
  const body = [`file "${folder}/${file}.ampletracker"`, ...(clip ? ['from c.notes -> notes'] : []), ...lines.split('\n')].map((l) => `  ${l}`).join('\n');
  const notes = marks ? NOTES : NOTES.replace(/;[a-z]+=[^" ]*/g, '');
  const song = `composition "t" { ample 4  tempo 120${changes ? `  ${changes}` : ''}  master-seed 1 }\n\n${clip ? notes : ''}tracker t ${place} {\n${body}\n}\n\n`
    + 'volume soft {\n  from t.audio -> audio\n}\n\nmaster out {\n  from soft.audio -> audio\n}\n';
  return { name, song, file, bars, clip, changes };
});

/** A short hash for every PIECE frames of a sound of interleaved floats, so a difference has a place. */
export function pieceHashes(sound, channels = 2) {
  const made = [], step = PIECE * channels;
  for (let at = 0; at < sound.length; at += step) {
    const part = Float32Array.from(sound.subarray(at, at + step), (v) => (v === 0 ? 0 : v));   // -0 and 0 are the same sound
    made.push(createHash('sha1').update(new Uint8Array(part.buffer)).digest('hex').slice(0, 12));
  }
  return made;
}

const markOf = (marks, name) => new RegExp(`;${name}=([^;]*)`).exec(marks)?.[1];

/** The notes of the clip as its take has them. */
export const clipNotes = () => /"([^"]+)"/.exec(NOTES)[1].split(' ').map((text) => {
  const [head] = text.split(';'), marks = text.slice(head.length), [bar, beat, beats, pitch, velocity] = head.split(':').map(Number), curve = markOf(marks, 'pitchcurve');
  return { bar, beat, beats, pitch, velocity, ...(markOf(marks, 'pan') ? { pan: Number(markOf(marks, 'pan')) } : {}), ...(curve ? { curves: { pitch: curve } } : {}) };
});

/** The tracker block t (or another name) of a song as the page gives it to prepareTracker: { params, sections, parts, notes }. */
export function blockOf({ song, clip }, name = 't') {
  const [, place, body] = new RegExp(`^tracker ${name} (at [^{]*)?\\{\\n([\\s\\S]*?)^\\}`, 'm').exec(song), params = {}, sections = [];
  let section = null;
  for (const line of body.split('\n').map((l) => l.trim()).filter((l) => l && !l.startsWith('from '))) {
    const [name, ...rest] = line.split(' '), value = rest.join(' ');
    if (line === '}') section = null;
    else if (line.endsWith('{')) sections.push(section = { kind: name, label: rest[0], params: {} });
    else (section?.params ?? params)[name] = value.replace(/^"(.*)"$/, '$1');
  }
  const parts = !place ? [] : place.trim().slice(3).split(',').map((p) => p.trim().split(' for ').map(Number)).map(([at, length]) => ({ at, length }));
  return { params, written: params, sections, parts, notes: clip };
}
