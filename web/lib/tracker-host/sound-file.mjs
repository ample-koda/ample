// The sound of a tracker as WAV files in the browser: the mix, or a file for every channel or instrument. The twin of src/Ample.Engine/Tracker/TrackerAudio.cs; the parts are
// made in groups of eight, because a run has eight lanes, and the mix does not depend on the lanes, so every group is the same performance.
import { TrackerPlayer, limits, trackerNotes } from '../tracker/index.mjs';
import { safeStem } from './paths.mjs';
import { prepareTracker } from './prepared.mjs';
import { barsFor } from './tempo.mjs';
import { parseRouting } from './routing.mjs';
import { trackerSequence } from '../tracker/model/pattern.mjs';
import { TrackerTail } from '../tracker/playing/options.mjs';
import { OUTPUTS, trackerPlaces, TrackerRun } from './run.mjs';

const CHUNK = 4096, LANES = OUTPUTS - 1, BREATH = 32;   // after so many pieces the page gets a turn
const MOST_BYTES = 1024 * 1024 * 1024;                  // what a page can hold at once without trouble

const word = (value) => String(value ?? '').replace(/\s+#.*$/, '').trim().replace(/^"(.*)"$/s, '$1');

/** The block without its place in the song and without an endless loop: what a file of its sound is made of. */
function alone(block) {
  const own = { ...(block ?? { params: {}, written: {}, sections: [] }), parts: [] };
  const drop = (params) => Object.fromEntries(Object.entries(params ?? {}).filter(([name, value]) => name !== 'bars' && name !== 'placements' && !(name === 'end' && word(value) === 'loop')));
  return { ...own, params: drop(own.params), written: drop(own.written) };
}

/** The channels or the instruments that sound, each with a name that can be a file name: [{ name, number }]. */
function partsOf(prepared, stems, signal) {
  const { module } = prepared, instruments = stems === 'instruments', used = new Set();
  for (const note of trackerNotes.events(prepared.plan, signal)) used.add(instruments ? note.instrument : note.channel);
  used.delete(0);
  return [...used].sort((a, b) => a - b).map((number) => {
    const own = (instruments ? module.instruments[number - 1] ?? module.samples[number - 1] : module.channels[number - 1])?.name ?? '';
    const kind = instruments ? `instrument ${String(number).padStart(3, '0')}` : `channel ${String(number).padStart(2, '0')}`;
    return { name: own.trim() === '' ? kind : `${kind} ${safeStem(own)}`, number };
  });
}

/** The same performance with the parts of one group on the lanes. */
function inLanes(prepared, group, instruments, signal) {
  const { module, settings } = prepared, most = instruments ? module.instruments.length || module.samples.length : module.channels.length, lanes = new Array(most).fill(0);
  group.forEach((part, i) => { if (part.number <= most) lanes[part.number - 1] = i + 1; });
  const none = (list) => new Array(list).fill(0);
  const options = {
    ...settings.options, laneOfChannel: instruments ? none(module.channels.length) : lanes, laneOfInstrument: instruments ? lanes : none(module.instruments.length || module.samples.length),
  };
  // the run only fills lanes that the routing names; what goes on them is said by the options
  const names = group.map((_, i) => `lane${i + 1}=${i + 1}`).join(' '), routing = parseRouting((name) => (name === 'lanes' ? names : null), null, []);
  return { ...prepared, settings: { ...settings, options, routing }, plan: TrackerPlayer.prepare(module, options, limits.default, signal) };
}

function header(frames, rate, floats) {
  const bytes = new Uint8Array(44), view = new DataView(bytes.buffer), width = floats ? 4 : 2, data = frames * 2 * width;
  [...'RIFF'].forEach((c, i) => { bytes[i] = c.charCodeAt(0); });
  [...'WAVEfmt '].forEach((c, i) => { bytes[8 + i] = c.charCodeAt(0); });
  [...'data'].forEach((c, i) => { bytes[36 + i] = c.charCodeAt(0); });
  view.setUint32(4, 36 + data, true);
  view.setUint32(16, 16, true);
  view.setUint16(20, floats ? 3 : 1, true);
  view.setUint16(22, 2, true);
  view.setUint32(24, rate, true);
  view.setUint32(28, rate * 2 * width, true);
  view.setUint16(32, 2 * width, true);
  view.setUint16(34, 8 * width, true);
  view.setUint32(40, data, true);
  return bytes;
}

function encode(from, frames, floats) {
  if (floats) return new Uint8Array(from.slice(0, 2 * frames).buffer);
  const to = new Int16Array(2 * frames);
  for (let i = 0; i < to.length; i++) {   // FloatTake.Round: a half goes away from zero
    const scaled = from[i] * 32768, whole = Math.floor(Math.abs(scaled) + 0.5);
    to[i] = scaled < 0 ? Math.max(-32768, -whole) : Math.min(32767, whole);
  }
  return new Uint8Array(to.buffer);
}

async function run(prepared, wanted, frames, floats, work, signal) {
  const player = new TrackerRun(prepared), outputs = new Array(OUTPUTS).fill(null), files = wanted.map(() => [header(frames, prepared.settings.clock.rate, floats)]);
  for (const slot of wanted) outputs[slot] = new Float32Array(2 * CHUNK);
  for (let at = 0, pieces = 1; at < frames; at += CHUNK, pieces++) {
    signal?.throwIfAborted();
    const count = Math.min(CHUNK, frames - at);
    player.render(outputs, count);
    wanted.forEach((slot, i) => files[i].push(encode(outputs[slot], count, floats)));
    if (pieces % BREATH === 0) { work((at + count) / frames); await new Promise((done) => { setTimeout(done, 0); }); }
  }
  return files;
}

/**
 * Makes the sound of a tracker: [{ name, parts }], parts being the pieces of a WAV file for a Blob. state is what a host gives ({ loaded, block, clock }), name the name of the
 * files, stems 'none', 'channels' or 'instruments'; wholeBars makes it end on a bar of the song. work(done) gets 0 to 1. warnings gets what a listener should know.
 */
export async function trackerSoundFiles({ loaded, block, clock }, { name, stems = 'none', wholeBars = false, floats = true }, work = () => {}, signal = null, warnings = []) {
  const one = alone(block), first = prepareTracker(one, loaded, clock, 1, null, limits.default, signal), exact = first.plan.lengthFrames;
  const bars = barsFor(exact, clock), frames = wholeBars ? (clock.song ? clock.song.barStart(bars + 1) : bars * clock.samplesPerBar) : exact;
  const prepared = bars === 1 ? first : prepareTracker(one, loaded, clock, bars, null, limits.default, signal), stem = safeStem(name);
  warnings.push(...prepared.warnings);
  if (loaded.module.plugins.some((p) => p.library !== '') && prepared.settings.pluginsOn) warnings.push('A browser has no plugins, so their part is not in this sound.');
  const list = stems === 'none' ? [] : partsOf(prepared, stems, signal), count = Math.max(1, list.length);
  if (stems !== 'none' && list.length === 0) throw new Error('Nothing plays in this module, so it has no parts.');
  if (count * frames * (floats ? 8 : 4) > MOST_BYTES) throw new Error('This is too much sound for a page to hold at once. Choose 16-bit or the mix, or export it with the Studio.');
  if (stems === 'none') return [{ name: `${stem}.wav`, parts: (await run(prepared, [0], frames, floats, work, signal))[0] }];
  const files = [];
  for (let at = 0; at < list.length; at += LANES) {
    const group = list.slice(at, at + LANES), lanes = inLanes(prepared, group, stems === 'instruments', signal);
    const made = await run(lanes, group.map((_, i) => i + 1), frames, floats, (done) => work((at + done * group.length) / list.length), signal);
    group.forEach((part, i) => files.push({ name: `${stem} ${part.name}.wav`, parts: made[i] }));
  }
  return files;
}

/**
 * One pad of a tracker, by its name in padNames: a lane from the beginning of the module, or one pattern once. Gives { left, right, rate, seconds }, seconds being the length of
 * its loop.
 */
export async function trackerPadSound({ loaded, block, clock }, name, signal = null) {
  const lane = Number(/^lane([1-8])(?: |$)/.exec(name)?.[1] ?? 0), pattern = lane ? -1 : Number(/^(\d+)(?: |$)/.exec(name)?.[1] ?? -1);
  const one = alone(block), first = prepareTracker(one, loaded, clock, 1, null, limits.default, signal), { module, settings } = first;
  if (lane === 0 && !module.patterns[pattern]) throw new Error(`The tracker has no pattern or lane "${name}" any more.`);
  if (lane > 0 && !settings.routing.lanes.has(lane)) throw new Error(`The tracker has no lane${lane} any more.`);
  let ready = first;
  if (lane === 0) {
    const from = module.sequences[0], alonePattern = { ...module, sequences: [trackerSequence('', Uint16Array.of(pattern), 0, from?.tempo ?? 1_250_000, from?.speed ?? 6)] };
    const options = { ...settings.options, sequence: 0, startOrder: 0, startRow: 0, endOrder: -1, endRow: 0, repeats: 0, tail: TrackerTail.Cut };
    ready = { ...first, module: alonePattern, plan: TrackerPlayer.prepare(alonePattern, options, limits.default, signal) };
  }
  const frames = ready.plan.lengthFrames, bars = barsFor(frames, clock);
  if (frames * 8 > MOST_BYTES) throw new Error('This is too long to play from a pad.');
  if (bars > 1) ready = { ...ready, places: trackerPlaces([], clock.samplesPerBar, bars, false, clock.song) };
  const player = new TrackerRun(ready), outputs = new Array(OUTPUTS).fill(null), piece = new Float32Array(2 * CHUNK), left = new Float32Array(frames), right = new Float32Array(frames);
  outputs[lane] = piece;
  for (let at = 0, pieces = 1; at < frames; at += CHUNK, pieces++) {
    signal?.throwIfAborted();
    const count = Math.min(CHUNK, frames - at);
    player.render(outputs, count);
    for (let i = 0; i < count; i++) { left[at + i] = piece[2 * i]; right[at + i] = piece[2 * i + 1]; }
    if (pieces % BREATH === 0) await new Promise((done) => { setTimeout(done, 0); });
  }
  return { left, right, rate: clock.rate, seconds: frames / clock.rate };
}
