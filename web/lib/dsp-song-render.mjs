// Renders the block 'fx' of a small conformance song (a melody clip feeding a synth or a sampler) with the browser twins, so a vector made by the engine from the same song can be compared.
// Only what the conformance songs use is read: the tempo, the melody of the first midi-clip and the sections of the block. Node-safe. @ample:dsp-song-render
import { blockSections } from './synth-editing.mjs';
import { renderSynth2Channels } from './clientside-synth2.mjs';
import { renderSynthOne } from './synth-one.mjs';
import { renderSeed } from './stable-rng.mjs';
import { tieFramesOf } from './note-frames.mjs';
import { parseCc } from './cc-lanes.mjs';
import { renderSampler2Channels, blockParameters } from './clientside-sampler-two.mjs';
import { renderPianoNotes } from './piano-core.mjs';
import { pianoWithGain } from './gain-curve.mjs';
import { mathOf } from './sample-math.mjs';
import { stepParams } from './ample-steps.mjs';
import { songVersionOf } from './statements.mjs';
import { sequencePreviewPlan, renderSequenceChannels } from './clientside-sequencer.mjs';
import { settingsOf } from './song-bend.mjs';
import { renderBassFrames } from './bass-core.mjs';
import { renderGuitarFrames } from './guitar-core.mjs';
import { guitarJob, guitarSampleNotes } from './clientside-guitar.mjs';
import { readWav, nativeRateOf } from './voice-sampler.mjs';
import { vocodeAudio } from './clientside-vocoder.mjs';
import { talkboxAudio } from './clientside-talkbox.mjs';

const NAMES = { C: 0, D: 2, E: 4, F: 5, G: 7, A: 9, B: 11 };
const pitchOf = (name) => {
  const m = /^([A-G])([#b]?)(-?\d+)$/.exec(name);
  if (!m) throw new Error(`not a note: ${name}`);
  return (Number(m[3]) + 1) * 12 + NAMES[m[1]] + (m[2] === '#' ? 1 : m[2] === 'b' ? -1 : 0);
};

/**
 * The melody of the first midi-clip of a song as notes { bar, beat, beats, pitch, velocity } (velocity 96 unless the song gives one).
 * A clip that writes `notes "bar:beat:beats:pitch:velocity"` gives those notes; a piece marked `;tie=N` carries tie: true (the pieces of one note over a bar line).
 */
export function songNotes(song, velocity = 96) {
  const written = /^[ \t]*notes\s+"([^"\n]*)"/m.exec(song)?.[1];
  if (written !== undefined) {
    return [...written.matchAll(/(\d+):([\d.]+):([\d.]+):(\d+):(\d+)(;tie=\d+)?/g)].map((m) => ({
      bar: Number(m[1]), beat: Number(m[2]), beats: Number(m[3]), pitch: Number(m[4]), velocity: Number(m[5]), ...(m[6] ? { tie: true } : {}),
    }));
  }
  const text = /melody ([^\n]*)/.exec(song)?.[1] ?? '', notes = [];
  let at = 0;
  for (const token of text.trim().split(/\s+/).filter(Boolean)) {
    // note name, then the length in beats after a colon; a length that is not a number is one beat (ClipShorthand.Melody)
    const m = /^([A-Ga-g][#b]?-?\d+)(?::([^:]*))?/.exec(token);
    if (!m) continue;
    // a fraction is a note value (1/4 is one beat), a number is beats
    const fraction = /^(\d+)\/(\d+)$/.exec(m[2] ?? '');
    const number = fraction ? (4 * Number(fraction[1])) / Number(fraction[2]) : Number(m[2]);
    const beats = m[2] !== undefined && Number.isFinite(number) && number > 0 ? number : 1;
    notes.push({ bar: 1 + Math.floor(at / 4), beat: at % 4, beats, pitch: pitchOf(m[1][0].toUpperCase() + m[1].slice(1)), velocity });
    at += beats;
  }
  return notes;
}

/** The controllers of the first midi-clip of a song, from its `cc "74=auto(1:20, 4:100)"` line, as [{ cc, value, unit }]. */
export function songControls(song) {
  const text = /^[ \t]*cc\s+"([^"\n]*)"/m.exec(song)?.[1];
  return text ? parseCc(text) : [];
}

/** The master seed of the composition line (0 when it has none). */
export const songMasterSeed = (song) => BigInt(/master-seed\s+(\d+)/.exec(song)?.[1] ?? 0);

/** The tempo of the composition line. */
export const songTempo = (song) => Number(/tempo (\d+(\.\d+)?)/.exec(song)?.[1] ?? 120);

/** Renders the synth block 'fx' of a song for one bar from bar 1: { sampleRate, channels }. specs: the "sections" of the synth template. */
export function renderSongSynth(song, specs, files = null, rate = 44100, bars = 1) {
  const lines = song.split(/\r?\n/), header = lines.findIndex((l) => /^synth fx \{/.test(l)), bpm = songTempo(song);
  if (header < 0) throw new Error('the song has no synth block fx');
  const samplesPerBar = Math.floor(4 * 60 * rate * 1000 / Math.round(bpm * 1000));
  // a block without sections is the plain synth (synth 1.x): its own twin, integer for integer
  const end = lines.findIndex((l, i) => i > header && /^\}/.test(l)), body = lines.slice(header + 1, end < 0 ? lines.length : end);
  if (!body.some((l) => l.includes('{'))) {
    const params = Object.fromEntries(body.map((l) => /^\s*([a-z-]+)\s+(.*?)\s*$/.exec(l)).filter((m) => m && m[1] !== 'from').map((m) => [m[1], m[2]]));
    const one = renderSynthOne(songNotes(song), params, { rate, firstBar: 1, bars, samplesPerBar, beatsPerBar: 4 });
    const float = (x) => Float32Array.from(x, (v) => v / 32768);
    return { sampleRate: rate, channels: one.right ? [float(one.left), float(one.right)] : [float(one.left)] };
  }
  const gain = /^[ \t]*gain\s+(-?[\d.]+)/m.exec(lines.slice(header).join('\n'))?.[1];
  const out = renderSynth2Channels({
    files, lines, header, block: 'fx', specs, notes: songNotes(song), controls: songControls(song), rate, firstBar: 1, bars, samplesPerBar, beatsPerBar: 4, bpm,
    gainDb: gain === undefined ? -6 : Number(gain), tieFrames: tieFramesOf({ ties: /^[ \t]*ties\s+(\S+)/m.exec(lines.slice(header).join('\n'))?.[1] }),
    seed: renderSeed('synth', songMasterSeed(song), 'fx'),
  });
  // the build writes 16 bits: what is louder than full scale is cut
  const clip = (channel) => Float32Array.from(channel, (v) => Math.max(-1, Math.min(32767 / 32768, v)));
  return { sampleRate: rate, channels: [clip(out.left), clip(out.right)] };
}

/** Renders the sampler block 'fx' of a song (one bar from bar 1). files: see loadProjectFiles; specs: the "sections" of the sampler template. */
export function renderSongSampler(song, specs, files, rate = 44100, bars = 1) {
  const lines = song.split(/\r?\n/), header = lines.findIndex((l) => /^sampler fx \{/.test(l)), bpm = songTempo(song);
  if (header < 0) throw new Error('the song has no sampler block fx');
  const samplesPerBar = Math.floor(4 * 60 * rate * 1000 / Math.round(bpm * 1000));
  const out = renderSampler2Channels({ lines, header, block: 'fx', specs, notes: songNotes(song), controls: songControls(song), files, rate, firstBar: 1, bars, samplesPerBar, beatsPerBar: 4,
    seed: renderSeed('sampler', songMasterSeed(song), 'fx') });
  return { sampleRate: rate, channels: [out.left, out.right] };
}

/** Renders the built-in piano block 'fx' of a song (one bar from bar 1), with its gain (a number or a curve) as the build applies it. */
export function renderSongPiano(song, specs = null, files = null, rate = 44100, bars = 1) {
  const lines = song.split(/\r?\n/), header = lines.findIndex((l) => /^piano fx \{/.test(l)), bpm = songTempo(song);
  if (header < 0) throw new Error('the song has no piano block fx');
  const samplesPerBar = Math.floor(4 * 60 * rate * 1000 / Math.round(bpm * 1000));
  const params = blockParameters(lines, header);
  const channel = pianoWithGain(renderPianoNotes(songNotes(song), rate, 1, bars, samplesPerBar, mathOf(params, songVersionOf(lines))), params, { samplesPerBar, rate, firstBar: 1 });
  return { sampleRate: rate, channels: [channel] };
}

/** Renders the sequencer block 'fx' of a song (its `sequence { }` section, one bar from bar 1) with the integer tones of the build: the mix output, with its gain. */
export async function renderSongSequencer(song, specs = null, files = null, rate = 44100, bars = 1) {
  const lines = song.split(/\r?\n/), header = lines.findIndex((l) => /^sequencer fx\b.*\{/.test(l)), bpm = songTempo(song);
  if (header < 0) throw new Error('the song has no sequencer block fx');
  const start = lines.findIndex((l, i) => i > header && /^\s*sequence\s*\{/.test(l)), end = lines.findIndex((l, i) => i > start && /^\s{2}\}/.test(l));
  const sequence = lines.slice(start + 1, end).map((l) => l.replace(/^ {4}/, '')).join('\n');
  const samplesPerBar = Math.floor(4 * 60 * rate * 1000 / Math.round(bpm * 1000));
  const plan = sequencePreviewPlan(sequence, '', 1, bars, 4, null, blockParameters(lines, header).swing);
  if (!plan) throw new Error('the browser cannot play this sequence');
  // the maths of the block (its math line, else the song version) bends its notes, as SampleMath.Of in Sequencer.cs
  const math = mathOf(settingsOf(lines, header), songVersionOf(lines));
  const played = stepParams('sequencer', blockParameters(lines, header), { version: songVersionOf(lines) });
  const out = await renderSequenceChannels(plan, played, rate, 1, bars, samplesPerBar, new AbortController().signal, math);
  return out.mix;
}

/** Renders the bass block 'fx' of a song (one bar from bar 1) with the browser bass (an approximation of the set's samples). */
export function renderSongBass(song, specs = null, files = null, rate = 44100, bars = 1) {
  const samplesPerBar = Math.floor(4 * 60 * rate * 1000 / Math.round(songTempo(song) * 1000));
  const gain = /^bass fx \{[^}]*?^[ \t]*gain\s+(.*?)\s*$/m.exec(song)?.[1] ?? '';
  return { sampleRate: rate, channels: [renderBassFrames(songNotes(song), { sampleRate: rate, firstBar: 1, bars, samplesPerBar, beatsPerBar: 4, gain })] };
}

/**
 * Renders the guitar block 'fx' of a song (one bar from bar 1) with the browser guitar: the note-named WAVs of its `set` folder among the song's files,
 * read at their own rate as the preview's decodeAudioData does.
 */
export function renderSongGuitar(song, specs = null, files = null, rate = 44100, bars = 1) {
  const lines = song.split(/\r?\n/), header = lines.findIndex((l) => /^guitar fx \{/.test(l));
  if (header < 0) throw new Error('the song has no guitar block fx');
  const samplesPerBar = Math.floor(4 * 60 * rate * 1000 / Math.round(songTempo(song) * 1000));
  const end = lines.findIndex((l, i) => i > header && /^\}/.test(l)), body = lines.slice(header + 1, end < 0 ? lines.length : end);
  const values = Object.fromEntries(body.map((l) => /^\s*([a-z-]+)\s+(.*?)\s*$/.exec(l)).filter((m) => m && m[1] !== 'from').map((m) => [m[1], m[2]]));
  const folder = String(values.set ?? '').trim().replace(/^"|"$/g, '') + '/';
  const inFolder = Object.keys(files ?? {}).filter((name) => name.startsWith(folder) && !name.slice(folder.length).includes('/'));
  const named = guitarSampleNotes(inFolder.map((name) => ({ name: name.slice(folder.length), path: name })));
  if (!named) throw new Error(`no note-named WAVs in ${folder}`);
  const samples = [...named].map(([pitch, file]) => {
    const bytes = files[file.path], sourceRate = nativeRateOf(bytes);
    return { pitch, sourceRate, samples: Float32Array.from(readWav(bytes, sourceRate).samples, (v) => v / 32768).buffer };
  });
  const { params, strums, stepsPerBar, apply } = guitarJob(values, { samplesPerBar, rate, firstBar: 1, length: bars * samplesPerBar });
  const activeBars = Array.from({ length: bars }, (_, i) => 1 + i);
  const channel = renderGuitarFrames({ samples, notes: songNotes(song), params, sampleRate: rate, firstBar: 1, bars, samplesPerBar, strums, activeBars, songBars: bars, stepsPerBar, beatsPerBar: 4 });
  return { sampleRate: rate, channels: apply([channel]) };
}


/**
 * Renders the vocoder block 'fx' of a song (one bar from bar 1): its modulator and carrier are import-audio blocks 'voice' and 'sound' of WAV files at the
 * song's rate among the song's files, cut to the bar as the build takes them.
 */
export async function renderSongVocoder(song, specs = null, files = null, rate = 44100, bars = 1) {
  return renderSongVoiced(song, files, rate, bars, 'vocoder');
}

/** Renders the talkbox block 'fx' of a song like renderSongVocoder: the voice is the import-audio 'voice', the sound that speaks the import-audio 'sound'. */
export async function renderSongTalkbox(song, specs = null, files = null, rate = 44100, bars = 1) {
  return renderSongVoiced(song, files, rate, bars, 'talkbox');
}

async function renderSongVoiced(song, files, rate, bars, type) {
  const samplesPerBar = Math.floor(4 * 60 * rate * 1000 / Math.round(songTempo(song) * 1000)), frames = bars * samplesPerBar;
  const lines = song.split(/\r?\n/);
  const bodyOf = (pattern) => {
    const header = lines.findIndex((l) => pattern.test(l)), end = lines.findIndex((l, i) => i > header && /^\}/.test(l));
    if (header < 0) throw new Error(`the song has no block ${pattern}`);
    return Object.fromEntries(lines.slice(header + 1, end).map((l) => /^\s*([a-z-]+)\s+(.*?)\s*$/.exec(l)).filter((m) => m && m[1] !== 'from').map((m) => [m[1], m[2]]));
  };
  const channelOf = (name) => {
    const bytes = files?.[bodyOf(new RegExp(`^import-audio ${name} `)).file];
    if (!bytes || nativeRateOf(bytes) !== rate) throw new Error(`the ${name} file must be a WAV at ${rate} Hz`);
    const read = readWav(bytes, rate).samples, out = new Float32Array(frames);
    for (let i = 0; i < Math.min(frames, read.length); i++) out[i] = read[i] / 32768;
    return out;
  };
  const voice = { sampleRate: rate, channels: [channelOf('voice')] }, sound = { sampleRate: rate, channels: [channelOf('sound')] };
  if (type === 'talkbox') return talkboxAudio(voice, sound, bodyOf(/^talkbox fx \{/));
  return vocodeAudio(voice, sound, bodyOf(/^vocoder fx \{/), undefined, { tempo: songTempo(song), beatsPerBar: 4, firstBar: 1 });
}
