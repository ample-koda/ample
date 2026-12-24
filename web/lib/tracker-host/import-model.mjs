// What a person wants to know of a module before anything is done with it, and the choices of an import. The twin of src/Ample.Engine/Tracker/TrackerFacts.cs and of the words of
// src/Ample.Serendipity/Tracker/TrackerImportWindow.cs; the Studio page and Remix show the same dialog.
import { limits, TrackerPlayer, trackerDependencies, trackerNotes } from '../tracker/index.mjs';
import { TrackerTail, trackerPlayOptions } from '../tracker/playing/options.mjs';
import { safeStem } from './paths.mjs';

const FORMATS = ['MOD', 'S3M', 'XM', 'IT', 'MPTM'], WARNING = 1, LEAST_BPM = 20, MOST_BPM = 300;   // the tempo of a song: limits in spec/tokens.json
const counted = (n, one) => `${n} ${one}${n === 1 ? '' : 's'}`;
const some = (names) => names.slice(0, 4).join(', ') + (names.length > 4 ? ` and ${names.length - 4} more` : '');
const words = (n, parts = 100) => String(Math.round(n * parts) / parts);

/** A length as minutes and seconds, such as 3:07. */
export function showTime(seconds) {
  const whole = Math.round(seconds);
  return `${Math.floor(whole / 60)}:${String(whole % 60).padStart(2, '0')}`;
}

/** The tempo that a person counts, the beats of a bar and how often the tempo changes, of a plan; null without rows. subsong counts from 1. */
export function tempoOfPlan(module, plan, subsong, signal = null) {
  const { sequences, patterns, profile } = module, orders = sequences[subsong - 1]?.orders ?? [], at = [...orders].find((o) => o < patterns.length);
  if (at === undefined) return null;
  const { tempo } = trackerNotes.project(plan, {}, signal);
  if (tempo.length === 0) return null;
  const first = patterns[at], beat = first.rowsPerBeat > 0 ? first.rowsPerBeat : profile.rowsPerBeat, measure = first.rowsPerMeasure > 0 ? first.rowsPerMeasure : profile.rowsPerMeasure;
  const beats = beat > 0 && measure % beat === 0 ? Math.min(16, Math.max(1, measure / beat)) : 4;
  return { bpm: tempo[0].tempoTenThousandths / 10000, beats, changes: tempo.filter((t, i) => i > 0 && t.tempoTenThousandths !== tempo[i - 1].tempoTenThousandths).length };
}

/** What there is to know of a module that was read: { module, sniff, issues, missing }, as TrackerReading gives it. */
export function factsOf({ module, sniff = null, issues = [] }, signal = null) {
  const subsongs = Array.from({ length: Math.max(1, module.sequences.length) }, (_, i) => {
    const options = trackerPlayOptions({ sequence: i, tail: TrackerTail.Cut }), plan = TrackerPlayer.prepare(module, options, limits.default, signal), tempo = tempoOfPlan(module, plan, i + 1, signal);
    const list = module.sequences[i];
    return {
      number: i + 1, name: list?.name ?? '', orders: list?.orders.length ?? 0, seconds: plan.lengthFrames / plan.options.sampleRate,
      bpm: tempo?.bpm ?? 0, beats: tempo?.beats ?? 4, tempoChanges: tempo?.changes ?? 0,
    };
  });
  const plugins = trackerDependencies.plugins(module).filter((p) => p.uses > 0 && p.format !== 'dmo' && p.format !== 'builtin');
  return {
    title: module.title, format: FORMATS[module.profile.format], madeWith: sniff?.madeWith ?? '', certain: sniff?.certain ?? true, profile: module.profile.name,
    channels: module.channels.length, patterns: module.patterns.length, samples: module.samples.length, instruments: module.instruments.length, subsongs,
    externalSamples: [...new Map(trackerDependencies.samples(module).map((s) => [s.safeName.toLowerCase(), s.safeName])).values()],
    plugins: plugins.map((p) => p.name || p.library), warnings: issues.filter((i) => i.severity === WARNING).map((i) => `${i.message} (${i.code})`),
  };
}

/** The lines above the choices. */
export function describeModule(file, facts) {
  const lines = [facts.title ? `${file}: "${facts.title}"` : file];
  const by = facts.madeWith === '' ? '' : facts.certain ? `, made with ${facts.madeWith}` : `, probably made with ${facts.madeWith} (a guess)`;
  lines.push(`${facts.format}${by}. ${counted(facts.channels, 'channel')}, ${counted(facts.patterns, 'pattern')}, ${counted(facts.samples, 'sample')}, `
    + `${showTime(facts.subsongs[0]?.seconds ?? 0)}.`);
  if (facts.externalSamples.length > 0) {
    lines.push(`Samples that are not in the file: ${some(facts.externalSamples)}. Put them in the folder of the samples; until then they are silent or stop the build.`);
  }
  if (facts.plugins.length > 0) lines.push(`Plugins it asks for: ${some(facts.plugins)}. They play when they are on this computer and you approve them.`);
  if (facts.warnings.length > 0) lines.push(`In the file: ${some(facts.warnings)}`);
  return lines;
}

/** One order list as the box with the subsongs shows it. */
export const describeSubsong = (s) => `${s.number}${s.name ? ` "${s.name}"` : ''}, ${showTime(s.seconds)}, ${words(s.bpm)} BPM`;

/** The ways to take a module in, with the words of the dialog. */
export const IMPORT_MODES = Object.freeze([
  { id: 'original', title: 'Play the original', more: 'The file is copied to the folder trackers and a tracker block plays it. It can be made editable later.' },
  { id: 'edit', title: 'Make it editable', more: 'The same, as a text with its samples next to it. The original file is not changed.' },
  { id: 'tracks', title: 'Turn it into AMPLE tracks', more: 'A clip and a sampler for every instrument, on a mixer. What does not translate is listed afterwards.' },
  { id: 'inspect', title: 'Inspect only', more: 'Look at the patterns and listen. Nothing is written.' },
]);

/** What the answers of the dialog can be: what does not go with the mode is off. */
export function choicesFor(mode, intoSong) {
  const looks = mode === 'inspect', text = mode === 'edit';
  return { song: !looks, subsong: !looks, lanes: !looks && mode !== 'tracks', takeTempo: !looks && intoSong, inline: text, flac: text, button: looks ? 'Open' : 'Import' };
}

/** What was lost, for the message afterwards. */
export const lostText = (lost) => (lost.length > 0 ? ` Not taken over: ${lost.slice(0, 6).join('; ')}${lost.length > 6 ? '; and more' : ''}.` : '');

const quoted = (path) => (/^[A-Za-z0-9_./:@+-]+$/.test(path) ? path : JSON.stringify(path));

/** A new song around one tracker block, for a page without a server that could make it: the tempo and the meter of the module, the block, and a master that hears it. */
export function songAround({ title, file, subsong = 1, facts }) {
  const name = safeStem(title || file.slice(file.lastIndexOf('/') + 1).replace(/\.[^.]+$/, '')).replace(/[^A-Za-z0-9_-]/g, '-').replace(/^[^A-Za-z]+/, '') || 'tracker';
  const song = facts.subsongs[subsong - 1] ?? facts.subsongs[0], tempo = song?.bpm > 0 ? words(Math.min(MOST_BPM, Math.max(LEAST_BPM, song.bpm)), 1000) : '120';
  const meter = song && song.beats !== 4 ? `  meter ${song.beats}/4` : '';
  // a title in a module can hold anything
  const shown = facts.title.replace(/[\u0000-\u001f\u007f-\u009f"\\{}]/g, '').trim() || name;
  return [
    `composition "${shown}" { ample 4  tempo ${tempo}${meter}  master-seed 1 }`, '',
    `tracker ${name} {`, `  file ${quoted(file)}`, ...(subsong > 1 ? [`  subsong ${subsong - 1}`] : []), '}', '',
    'master out {', `  from ${name}.audio -> audio`, '}', '',
  ].join('\n');
}
