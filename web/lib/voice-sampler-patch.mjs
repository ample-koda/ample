// The sections of a sampler 2.0 block: the JavaScript twin of SynthPatchReader.ReadSampler (src/Ample.Audio/Voice/SamplerPatchReader.cs). @ample:voice-sampler-patch
import { forKind, specOf, one, percent, indexOf, adsr, points, lfo, AmpleError, readVoiceRules } from './voice-synth-patch.mjs';
import { echoTime, roundHalfEven } from './effect-sections.mjs';
import { takes } from './voice-filters.mjs';
import { modMatrixProblems } from './voice-modmatrix.mjs';
import { readShaper } from './voice-shaper.mjs';

export const MAX_FIT_MS = 600000;
const DESTINATION = /^(amp\.(level|pitch|pan)|filter[12]\.(cutoff|resonance)|lfo[1-8]\.depth)$/, SHAPER_DESTINATION = /^shaper\.(drive|bias|mix)$/;

function readSlices(r) {
  const points = r.text('points').replace(/ms/g, '').replace(/,/g, ' ').split(/\s+/).filter(Boolean).map((t) => {
    if (!/^[+-]?(\d+(\.\d+)?|\.\d+)([eE][+-]?\d+)?$/.test(t)) throw r.fail('points are the start of each part after the first in ms, ascending (points 250 600 1100)');
    return Number(t);
  });
  points.forEach((ms, i) => { if (ms <= 0 || (i > 0 && ms <= points[i - 1])) throw r.fail('points are the start of each part after the first in ms, ascending (points 250 600 1100)'); });
  const count = Math.trunc(r.num('count'));
  if (points.length + 1 > 36) throw r.fail('there are at most 36 parts');
  if (r.choice('mode') === 'transients') {
    if (points.length > 0) throw r.fail('points and mode transients do not go together');
    return { count, firstKey: Math.trunc(r.num('first-key')), pointsMs: points, transients: true, sensitivity: roundHalfEven(r.num('sensitivity')), gapMs: r.num('gap') };
  }
  return count === 0 && points.length === 0 ? null : { count: points.length > 0 ? points.length + 1 : count, firstKey: Math.trunc(r.num('first-key')), pointsMs: points };
}

function readRange(r, name, min, max) {
  const parts = r.text(name).trim().split('-').map((t) => t.trim());
  const lo = /^\d+$/.test(parts[0]) ? Number(parts[0]) : NaN, hi = /^\d+$/.test(parts[parts.length - 1]) ? Number(parts[parts.length - 1]) : NaN;
  if (parts.length > 2 || !(lo >= min && hi <= max && lo <= hi)) throw r.fail(`${name} is a range from ${min} to ${max} like 36-48, or one number`);
  return [lo, hi];
}

// the loop section inside a zone (mode off or no section: the zone takes the loop of the block)
function zoneLoop(block, zone, specs) {
  const node = zone.sections?.find((c) => c.kind === 'loop');
  if (!node) return null;
  const loop = forKind(block, specOf(specs, 'zone').sections, 'loop', node, `zone ${zone.label} loop`);
  if (loop.choice('mode') === 'off') return null;
  const start = loop.num('start'), end = loop.num('end');
  if (end > 0 && end <= start) throw loop.fail('end must come after start (0 ms: the end of the played part)');
  return { mode: loop.choice('mode'), startMs: start, endMs: end, crossfadeMs: loop.num('crossfade'), release: loop.choice('release') };
}

/** The highest number of a choke group and the longest name (ChokeGroup.MaxNumber, MaxName). */
export const CHOKE_GROUP_MAX = 128, CHOKE_NAME_MAX = 32;

/**
 * Reads a choke group as written (twin of ChokeGroup.TryRead): '' and 0 are none, a number 1 to 128 stays a number, a name is lower case.
 * Returns { key } or { error }.
 */
export function readChokeGroup(written) {
  const text = String(written ?? '').trim().replace(/^"+|"+$/g, '').trim();
  if (!text) return { key: '' };
  if (/^[0-9+\-.]/.test(text)) {
    if (/^[0-9]+$/.test(text) && Number(text) <= CHOKE_GROUP_MAX) return { key: Number(text) === 0 ? '' : String(Number(text)) };
    return { error: `group ${text} is not a number from 0 to ${CHOKE_GROUP_MAX} or a name` };
  }
  const name = text.toLowerCase();
  if (name.length > CHOKE_NAME_MAX || !/^[a-z][a-z0-9_-]*$/.test(name)) {
    return { error: `group ${text} is not a number from 0 to ${CHOKE_GROUP_MAX} or a name (a letter, then letters, digits, - or _, at most ${CHOKE_NAME_MAX})` };
  }
  return { key: name };
}

/** The groups of a block as numbers (twin of ChokeGroup.Numbers): a number keeps its value, a name counts from 129 in ordinal order. */
export function chokeGroupNumbers(keys) {
  const numbers = new Map([['', 0]]);
  const names = [...new Set(keys.filter((k) => k && !/^[0-9]/.test(k)))].sort((a, b) => (a < b ? -1 : a > b ? 1 : 0));
  names.forEach((name, i) => numbers.set(name, CHOKE_GROUP_MAX + 1 + i));
  for (const k of keys) if (k && /^[0-9]/.test(k)) numbers.set(k, Number(k));
  return numbers;
}

// a choke group as written, one reader for the zones and the choke section
function group(r, name) {
  const read = readChokeGroup(r.text(name));
  if (read.error) throw r.fail(read.error);
  return read.key;
}

function readZones(block, sections, specs) {
  const nodes = sections.filter((s) => s.kind === 'zone').sort((a, b) => indexOf(block, a, 128, 'zone') - indexOf(block, b, 128, 'zone'));
  if (!nodes.length) return null;
  const keys = [];
  const zones = nodes.map((s) => {
    const r = forKind(block, specs, 'zone', s), file = r.text('file');
    if (!file.length) throw r.fail('a zone needs a file');
    const [keyLo, keyHi] = readRange(r, 'keys', 0, 127), [velLo, velHi] = readRange(r, 'velocity', 1, 127), g = group(r, 'group'), cuts = group(r, 'cuts');
    if (cuts && !g) throw r.fail('cuts needs a group: the notes of the group cut the notes of the group named by cuts');
    keys.push([g, cuts]);
    const root = Math.trunc(r.num('root')), loop = zoneLoop(block, s, specs);
    return { file, keyLo, keyHi, velLo, velHi, root, tuneCents: r.num('tune'), gainDb: r.num('gain'), group: 0, cuts: 0, pan: percent(r, 'pan'), loop };
  });
  const numbers = chokeGroupNumbers(keys.flat());
  return zones.map((z, i) => ({ ...z, group: numbers.get(keys[i][0]), cuts: numbers.get(keys[i][1]) }));
}

// the filters, envelopes, LFOs and matrix of a sampler (twin of ReadSamplerVoice)
function readVoice(block, sections, specs, maths) {
  const filters = [];
  const filterNodes = sections.filter((s) => s.kind === 'filter').sort((a, b) => indexOf(block, a, 2, 'filter') - indexOf(block, b, 2, 'filter'));
  filterNodes.forEach((s, i) => {
    if (indexOf(block, s, 2, 'filter') !== i + 1) throw new AmpleError(`${block}: filter ${s.label}: the filters are numbered 1, 2 without gaps (expected filter ${i + 1})`);
    const r = forKind(block, specs, 'filter', s), type = r.choice('type'), model = r.choice('model');
    if (!takes(model, type)) throw r.fail(`a ${model} filter has no ${type}`);
    filters.push({
      spec: {
        type, model, slope: Number(r.choice('slope')), cutoff: r.num('cutoff'), resonance: r.num('resonance'), drive: r.num('drive'), gainDb: r.num('gain'),
        keyTracking: r.num('key-tracking'), velocity: r.num('velocity'), envelopeAmount: r.num('env-amount'), vowel: r.num('vowel'),
        envelopeLaw: r.choice('env-law'), maths,
      },
      env: r.written('env') ? Math.trunc(r.num('env')) : Math.min(8, i + 1),
    });
  });
  const envelopes = new Array(8).fill(null);
  for (const s of sections.filter((x) => x.kind === 'env')) {
    const n = indexOf(block, s, 8, 'env');
    if (envelopes[n - 1]) throw new AmpleError(`${block}: env ${n} is written twice`);
    const r = forKind(block, specs, 'env', s), text = r.text('points'), bipolar = r.choice('output') === 'bipolar', invert = r.flag('invert');
    envelopes[n - 1] = text.length ? { adsr: null, multi: points(r, text), bipolar, invert } : { adsr: adsr(r), multi: null, bipolar, invert };
  }
  const lfos = new Array(8).fill(null);
  for (const s of sections.filter((x) => x.kind === 'lfo')) {
    const n = indexOf(block, s, 8, 'lfo');
    if (lfos[n - 1]) throw new AmpleError(`${block}: lfo ${n} is written twice`);
    lfos[n - 1] = lfo(forKind(block, specs, 'lfo', s));
  }
  const mods = sections.filter((x) => x.kind === 'mod').sort((a, b) => indexOf(block, a, 256, 'mod') - indexOf(block, b, 256, 'mod')).map((s) => {
    const r = forKind(block, specs, 'mod', s);
    return { source: r.text('from'), destination: r.text('to'), amount: percent(r, 'amount'), curve: r.choice('curve'), via: r.text('via'), smoothMs: r.num('smooth') };
  });
  const last = (list) => list.reduce((m, e, i) => (e ? i + 1 : m), 0);
  const shaper = readShaper(block, sections, specs);
  const counts = { oscillators: 0, filters: filters.length, envelopes: last(envelopes), lfos: last(lfos), operators: 0, links: 0, shaper: !!shaper };
  const problems = modMatrixProblems(mods, counts);
  if (problems.length) throw new AmpleError(`${block}: ${problems[0]}`);
  for (const m of mods) {
    if (shaper && SHAPER_DESTINATION.test(m.destination)) continue;
    if (DESTINATION.test(m.destination) && (!/^filter(\d)/.test(m.destination) || Number(/^filter(\d)/.exec(m.destination)[1]) <= filters.length)) continue;
    throw new AmpleError(`${block}: "${m.destination}" is not a destination of a sampler (filterN.cutoff, filterN.resonance, lfoN.depth, amp.level, amp.pan, amp.pitch; `
      + 'shaper.drive, shaper.bias, shaper.mix with a shaper section)');
  }
  return filters.length === 0 && mods.length === 0 && !shaper ? null : { filters, envelopes, lfos, mods, shaper };
}

/** Twin of SamplerVersions.PlayBesideZonesMessage. */
export const PLAY_BESIDE_ZONES = 'play does nothing in a sampler with zones or an SFZ file: each zone plays its own file whole.';

/** Twin of SamplerVersions.PlayBesideZones: the play section next to zone or sfz sections in an ample 2 song (refused there; ample 1 ignores it), or null. */
export function playBesideZones(sections, version) {
  if (version < 2 || !sections.some((s) => s.kind === 'zone' || s.kind === 'sfz')) return null;
  return sections.find((s) => s.kind === 'play') ?? null;
}

/** The settings of the sections of a sampler (twin of ReadSampler). bpm and beatsPerBar are for a length in note values or bars. */
/** Whether a new note of a sampler cuts its own sounding notes: self on, or a group that cuts itself (SamplerPatch.CutsItself). */
export const cutsItself = (patch) => Boolean(patch.chokeSelf || (patch.chokeGroup && patch.chokeGroup === patch.chokeCuts));

/**
 * The samplers whose notes cut a sampler through its group (twin of ChokeGroup.Links): every other sampler 2.0 whose choke cuts names the group of
 * `name`. blocks: [{ name, chokeGroup, chokeCuts }] of the samplers 2.0 with a choke section of the song.
 */
export function chokeGroupPeers(name, blocks) {
  const me = blocks.find((b) => b.name === name);
  if (!me?.chokeGroup) return [];
  return blocks.filter((b) => b.name !== name && b.chokeCuts === me.chokeGroup).map((b) => b.name);
}

/**
 * The choke sections of the voices of a drums or drum-voice block (twin of ChokeGroup.Voices): a Map of voice name (lower case) to { group, cuts, self },
 * '' for no group. sections: the top-level sections of the block as read (blockSectionsAsRead).
 */
export function voiceChokes(sections) {
  const found = new Map();
  for (const voice of (sections ?? []).filter((s) => s.kind === 'voice' && s.label)) {
    const choke = (voice.sections ?? []).filter((s) => s.kind === 'choke').at(-1);
    if (!choke) continue;
    const value = (n) => choke.params?.findLast?.((p) => p.name === n)?.value;
    const self = String(value('self') ?? '').trim().replace(/^"|"$/g, '').trim();
    found.set(voice.label.toLowerCase(), { group: readChokeGroup(value('group')).key ?? '', cuts: readChokeGroup(value('cuts')).key ?? '', self: self === 'on' });
  }
  return found;
}

/** The groups the voices of a drum block cut (twin of ChokeGroup.GroupsCut), in ordinal order. */
export const voiceGroupsCut = (chokes) => [...new Set([...chokes.values()].map((v) => v.cuts).filter(Boolean))].sort();

/** The group and the cuts of the choke section of a sampler ({ chokeGroup, chokeCuts }, '' for none or a value that is not a group). */
export function chokeSectionGroups(sections) {
  const choke = (sections ?? []).filter((s) => s.kind === 'choke').at(-1), value = (n) => choke?.params?.find?.((p) => p.name === n)?.value;
  return { chokeGroup: readChokeGroup(value('group')).key ?? '', chokeCuts: readChokeGroup(value('cuts')).key ?? '' };
}

export function readSampler(block, sections, specs, bpm = 120, beatsPerBar = 4, maths = undefined) {
  for (const once of ['play', 'amp', 'choke', 'loop', 'sustain-loop', 'voice', 'tracking', 'velocity', 'slices', 'release-sample', 'sfz', 'shaper']) {
    if (sections.filter((s) => s.kind === once).length > 1) throw new AmpleError(`${block}: there is more than one ${once} section`);
  }
  const play = forKind(block, specs, 'play', one(sections, 'play')), start = play.num('start'), end = play.num('end');
  if (end > 0 && end <= start) throw play.fail('end must come after start (0 ms: the end of the file)');
  const a = forKind(block, specs, 'amp', one(sections, 'amp')), amp = adsr({ ...a, choice: (n) => (n === 'retrigger' ? 'zero' : a.choice(n)) });
  const fit = echoTime(play, 'fit', bpm, beatsPerBar, MAX_FIT_MS);
  if (fit === 0 && play.written('stretch')) throw play.fail('stretch needs a length: fit 1 bar');
  const choke = forKind(block, specs, 'choke', one(sections, 'choke')), loop = forKind(block, specs, 'loop', one(sections, 'loop'));
  const velocity = forKind(block, specs, 'velocity', one(sections, 'velocity')), tracking = forKind(block, specs, 'tracking', one(sections, 'tracking'));
  let looped = null;
  if (loop.choice('mode') !== 'off') {
    const loopStart = loop.num('start'), loopEnd = loop.num('end');
    if (loopEnd > 0 && loopEnd <= loopStart) throw loop.fail('end must come after start (0 ms: the end of the played part)');
    looped = { mode: loop.choice('mode'), startMs: loopStart, endMs: loopEnd, crossfadeMs: loop.num('crossfade'), release: loop.choice('release') };
  }
  const held = forKind(block, specs, 'sustain-loop', one(sections, 'sustain-loop')), voiced = forKind(block, specs, 'voice', one(sections, 'voice'));
  let sustainLoop = null;
  if (held.choice('mode') !== 'off') {
    const heldStart = held.num('start'), heldEnd = held.num('end');
    if (heldEnd > 0 && heldEnd <= heldStart) throw held.fail('end must come after start (0 ms: the end of the played part)');
    sustainLoop = { pingPong: held.choice('mode') === 'ping-pong', startMs: heldStart, endMs: heldEnd };
  }
  const releaseSection = forKind(block, specs, 'release-sample', one(sections, 'release-sample')), releaseFile = releaseSection.text('file');
  const sfz = forKind(block, specs, 'sfz', one(sections, 'sfz')).text('file');
  return {
    startMs: start, endMs: end, reverse: play.flag('reverse'), amp, fitMs: fit, stretch: play.choice('stretch'), chokeSelf: choke.flag('self'), chokeFadeMs: choke.num('fade'),
    loop: looped, tracking: percent(tracking, 'pitch'), tuneCents: roundHalfEven(tracking.num('tune')), keepFormants: tracking.choice('formant') === 'keep', velocityPitchCents: velocity.num('pitch'),
    velocityStartMs: velocity.num('start'), voice: readVoice(block, sections, specs, maths), slices: readSlices(forKind(block, specs, 'slices', one(sections, 'slices'))),
    release: releaseFile.length ? { file: releaseFile, gainDb: releaseSection.num('gain'), velocity: percent(releaseSection, 'velocity') } : null,
    zones: readZones(block, sections, specs), sfz: sfz.length ? sfz : null, pan: percent(a, 'pan'),
    chokeGroup: group(choke, 'group'), chokeCuts: group(choke, 'cuts'),
    sustainLoop, rules: readVoiceRules(block, voiced, 'poly'), tuningFile: voiced.text('tuning'), tuningRoot: Math.trunc(voiced.num('tuning-root')),
  };
}

/** Notes that cut a sampler: null means the browser cannot read them (meter, ties, size), so the sampler uses its take, with the reason. */
export function chokeNotesOrThrow(notes, what) {
  if (notes === null || notes === undefined) throw new Error(`${what}: its notes cannot be read in the browser`);
  return notes;
}
