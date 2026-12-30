// The browser render of a sampler 2.0 block: the sections are read with the twin of the build's reader (readSampler) and the notes are played by the twin of the engine
// (renderSampler). The files of the project come from the caller (a map of the path in the project to the bytes of the WAV), see loadProjectFiles. @ample:clientside-sampler-two
import { checkPreviewCost, sampler2Cost } from './preview-cost.mjs';
import { blockSectionsAsRead as blockSections } from './synth-editing.mjs';
import { splitStatements, songVersionOf } from './statements.mjs';
import { readSampler, playBesideZones } from './voice-sampler-patch.mjs';
import { renderSampler } from './voice-sampler.mjs';
import { sfzZones, loadAsked } from './sfz-twin.mjs';
import { cutRange } from './pre-roll.mjs';
import { splitAtBars } from './note-frames.mjs';
import { gainCurvePlan } from './gain-curve.mjs';
import { foldChannels } from './clientside-note-preview.mjs';
import { mathOf } from './sample-math.mjs';
import { freePhaseBar, sfzKeyReading } from './sound-words.mjs';
import { voiceVersion } from './drum-grid.mjs';
import { asLines } from './one-line-block.mjs';

export { splitAtBars };

export const sampler2WorkingSetBytes = (frames) => frames * 2 * 8 * 3;
const PARAMETERS = ['enabled', 'file', 'root', 'mode', 'gain', 'release', 'ties', 'free-phase', 'sfz-keys', 'pulse-offset'];

/** The parameters written directly in a block (not in a section): { file, root, ... } as written, without quotes. `names` are the words of the block, or null for all. */
export function blockParameters(lines, header, version = songVersionOf(lines), names = PARAMETERS) {
  lines = asLines(lines, header).lines;
  const params = {};
  let depth = 0;
  for (let i = header + 1; i < lines.length; i++) {
    const text = lines[i].trim();
    if (text.startsWith('}') && depth === 0) break;
    const opens = (text.match(/\{/g) ?? []).length, closes = (text.match(/\}/g) ?? []).length;
    if (depth === 0 && opens === 0) {
      for (const statement of splitStatements(text, version)) {   // settings may share a line, split by ;
        const m = /^([a-z-]+)\s+(.*)$/.exec(statement.text);
        if (m && m[1] !== 'from' && (names?.includes(m[1]) ?? true)) params[m[1]] = m[2].trim().replace(/^"|"$/g, '');
      }
    }
    depth += opens - closes;
  }
  return params;
}

/** The files a sampler block names (the file, the zones, the release sample, the tuning): the paths the caller has to load. */
export function samplerFiles(lines, header, block, specs, bpm = 120, beatsPerBar = 4) {
  const params = blockParameters(lines, header), two = readSampler(block, sectionsAsBuilt(lines, header), specs, bpm, Math.trunc(beatsPerBar));
  return [...new Set([params.file, ...(two.zones ?? []).map((z) => z.file), two.release?.file, two.sfz, two.tuningFile].filter(Boolean))];
}

/** Loads the bytes of the files of a project: names -> { name: Uint8Array } with a loader (name) => Promise<Uint8Array> (a fetch of the project file in the page). */
export async function loadProjectFiles(names, load) {
  const files = {};
  await Promise.all(names.map(async (name) => { files[name] = await load(name); }));
  return files;
}

/**
 * Renders the notes of a sampler 2.0 block to { left, right } Float32Arrays. lines/header: the song text as lines and the 0-based line of the block header; specs: the
 * "sections" of the sampler template; notes: { bar, beat, beats, pitch, velocity, tie } as the preview resolves them; files: see loadProjectFiles.
 */
export const SAMPLER2_PRE_ROLL_BARS = 16;   // about 1.3 s of a plain sampler on the owner's PC (78 ms a bar at 44.1 kHz; a filter and an LFO: 1.4 s a bar)

/** Whether a patch has an LFO that runs free: its value comes from the note's frame in the take, which starts at bar 1. */
export const sampler2RunsFree = (patch) => (patch.voice?.lfos ?? []).some((lfo) => lfo?.retrigger === 'free');

// play next to zones or an SFZ file does nothing in an ample 2 song (AMP2106 is a warning in the build): the preview builds the sections without it, as the build does
function sectionsAsBuilt(lines, header) {
  const sections = blockSections(lines, header);
  return playBesideZones(sections, songVersionOf(lines)) ? sections.filter((s) => s.kind !== 'play') : sections;
}

export function renderSampler2Channels(given) {
  // onSpan: the notes of a block made on the clock of a song with later tempos or meters stand on one long bar and are not split (the build does not split them)
  const args = { ...given, notes: given.onSpan ? (given.notes ?? []) : splitAtBars(given.notes ?? [], given.beatsPerBar ?? 4) };
  // the build makes the take from bar 1 and the range is cut from it (#1813); a sampler carries state from note to note (round robins, random picks, the choke and
  // the release of a held note), so a range with a note before it is cut from a render from bar 1; so is a free LFO (#2018 review: it read the frame of the render)
  const { notes, firstBar, bars, samplesPerBar, rate, beatsPerBar = 4, maxPreRollBars = Infinity } = args;
  // plain: a block without sections is a 1.x sampler in the build (no patch: the hold note fades inside its length, no release after it)
  const patch = args.plain ? null : readSampler(args.block, sectionsAsBuilt(args.lines, args.header), args.specs,
    args.readBpm ?? rate * 60 * beatsPerBar / samplesPerBar, args.readBeats ?? Math.trunc(beatsPerBar));
  const from = notes.some((n) => (n.bar ?? 1) < firstBar) || (patch && sampler2RunsFree(patch)) ? 1 : firstBar;
  if (firstBar - from > maxPreRollBars) throw new Error(`Sampler preview: the range needs ${firstBar - from} bars before it (limit ${maxPreRollBars}).`);
  // the working set of the render from bar 1 and the cut range, checked before the render (#2018 review)
  const budget = { bytes: sampler2WorkingSetBytes, limit: 256 * 1024 * 1024, name: 'Sampler preview' };
  return cutRange(from, { firstBar, bars, samplesPerBar, budget },
    (first, count) => renderSamplerBars({ ...args, firstBar: first, bars: count }));
}

function renderSamplerBars({ plain = false, wide = false, readBpm = null, readBeats = null, lines, header, block, specs, notes, files, rate, firstBar, bars,
  samplesPerBar, beatsPerBar = 4, seed = 0n, chokeNotes = [], controls = [], ctlPoints = null, origin = 1 }) {
  const frames = bars * samplesPerBar;
  if (!Number.isSafeInteger(frames) || frames < 1 || sampler2WorkingSetBytes(frames) > 256 * 1024 * 1024) throw new Error('Sampler preview exceeds its working-set limit.');
  const bpm = rate * 60 * beatsPerBar / samplesPerBar;
  // a curve on the gain: played at the default gain, the curve scales the take afterwards (GainCurve.cs); a flat curve is its value. The curve is read at the
  // bars rendered here, so a pre-roll render cut by renderSampler2Channels gives the same samples in the range
  const gain = gainCurvePlan('sampler', blockParameters(lines, header), { samplesPerBar, rate, firstBar, length: frames }), params = gain.params;
  // ReadSampler and SamplerVoice.Shape get (int)r.BeatsPerBar in the engine (OneShotSampler.cs): a bar of 7/8 is 3 quarter notes there (#2018 review 3)
  const sections = sectionsAsBuilt(lines, header), version = voiceVersion('sampler', sections, songVersionOf(lines));
  const maths = mathOf(blockParameters(lines, header), version);   // the block's maths (#2515): the voice, its filters and its gains
  const patch = plain ? null : readSampler(block, sections, specs, readBpm ?? bpm, readBeats ?? Math.trunc(beatsPerBar), maths);
  const out = renderSampler({ wide, params, patch, notes, chokeNotes, files, rate, firstBar, bars, samplesPerBar, beatsPerBar, bpm, seed, block, controls, ctlPoints,
    ampleVersion: version, maths, freeBar: freePhaseBar(blockParameters(lines, header), songVersionOf(lines), origin),
    sfzKeys: sfzKeyReading(blockParameters(lines, header), songVersionOf(lines)) });
  if (!gain.curve) return out;
  const [left, right] = gain.apply([out.left, out.right]);
  return { ...out, left, right };
}

/**
 * Loads the files a sampler 2.0 block names with load(name) => Promise<Uint8Array> and renders it. The same arguments as renderSampler2Channels, without files, plus load.
 * A file that cannot be loaded or a feature the twin does not have throws: the caller keeps the built take then.
 */
export async function previewSampler2({ load, costLimit = Infinity, ...args }) {
  if (Number.isFinite(costLimit)) checkPreviewCost(sampler2Cost(args), costLimit);   // before any file is loaded or rendered
  const bpm = args.rate * 60 * (args.beatsPerBar ?? 4) / args.samplesPerBar;
  const names = samplerFiles(args.lines, args.header, args.block, args.specs, bpm, args.beatsPerBar ?? 4), sfz = readSampler(args.block, sectionsAsBuilt(args.lines, args.header), args.specs, bpm).sfz;
  // a pack: file is found by the build in the installed packs; the page has no route to it, so the built take stays
  if (sfz?.startsWith('pack:')) throw new Error('The SFZ file of an installed pack is played by the build, not by the preview.');
  const files = await loadProjectFiles(names, load);
  // the SFZ file names its includes and samples: they are loaded as the reader asks for them
  if (sfz) await loadAsked(files, load, () => sfzZones({ files, rate: args.rate, dry: true }, sfz, 0));
  return renderSampler2Channels({ ...args, files });
}

/**
 * The piano roll's audition of one note of a sampler 2.0: the note at bar 1, beat 0, through the same twin the song's preview uses, so a sliced or zoned
 * block plays the slice or zone of that key, not the whole file. note = { pitch, velocity }, beats = its length; bars cover the note and its release.
 */
export function auditionSampler2({ note, beats, ...args }) {
  const notes = [{ bar: 1, beat: 0, beats, pitch: note.pitch, velocity: note.velocity ?? 100 }];
  return previewSampler2({ ...args, notes, firstBar: 1, bars: args.bars ?? 1 });
}

/**
 * The sections of a block as the key of a roll audition, read once per song text: the roll asks for the key of every note it schedules, and a
 * song text is a new string only when the song changed. key(text, header) -> the JSON of the block's sections.
 */
export function createSectionsKeys() {
  let seen, lines, keys = new Map();
  const of = (text) => {
    if (text !== seen) { seen = text; lines = String(text).split(/\r?\n/); keys = new Map(); }
    return lines;
  };
  return {
    lines: of,
    key(text, header) {
      const all = of(text);
      if (!keys.has(header)) keys.set(header, JSON.stringify(blockSections(all, header)));
      return keys.get(header);
    },
  };
}

/** The roll's audition of a sampler 2.0 key: the 2.0 twin of the note, then the block's `channels` (mono folds left and right) as the song preview does. */
export async function rollSampler2({ channels, ...args }) {
  const out = await auditionSampler2(args);
  return foldChannels([out.left, out.right], channels);
}
