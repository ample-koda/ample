// The built-in drum kits in the browser: the kit voices of DrumKits.cs rendered by the drum-voice twin and played as the server plays a sampled kit (SampledInstruments.KitHitsOf)
// for beat-A, beat-B and their song. Sample for sample the server's take (vectors `drumkit:<kit>:song`). @ample:drum-kits
import { KIT_VOICES } from './drum-kits-table.mjs';
import { isTableKit, kitVoiceTexts, kitVoiceOf, kitGainDb } from './drum-kit-names.mjs';
import { readVoiceFile } from './drum-voice-file.mjs';
import { drumVoiceOf, renderDrumVoice } from './drum-voice.mjs';
import { playKit, mixHitSamples, mixHits, mixHitsFloat, classify } from './drum-kit-play.mjs';
import { voiceSet, setFromData, RUSTY, RUSTY_FOLDER } from './drum-sample-set.mjs';
import { gainQ15Wide } from './volume-auto.mjs';
import { songVersionOf } from './statements.mjs';
import { mathOf } from './sample-math.mjs';
import { keepsVoicePeaks } from './sound-words.mjs';
import { forkKey, hash64, hex } from './note-random.mjs';
import { sourcesOf, sectionsOf, isSynth, isFile, isSynthAtNote, bare } from './drum-sources.mjs';

export const KIT_NAMES = Object.keys(KIT_VOICES);

// C# Math.Round: halves go to the even number
function roundEven(x) {
  const f = Math.floor(x), d = x - f;
  return d < 0.5 ? f : d > 0.5 ? f + 1 : (f % 2 === 0 ? f : f + 1);
}

const ONE = 32768;
const voiceCache = new Map();
/** The voice of a kit as the drum-voice twin reads its text. */
export function kitVoice(kit, name) {
  const key = `${kit}/${name}`, texts = kitVoiceTexts(kit);
  if (voiceCache.has(key)) return voiceCache.get(key);
  const text = texts?.[name];
  if (text === undefined) throw new Error(`The kit ${kit} has no voice ${name}.`);
  const { voices, problems } = readVoiceFile(`voice ${name} {\n${text}\n}`);
  if (problems.length) throw new Error(`The built-in drum kit ${kit}: ${problems[0]}.`);
  const section = voices[0], options = Object.fromEntries(section.params.map((p) => [p.name, p.value]));
  const voice = drumVoiceOf(options, name, section.sections);
  voiceCache.set(key, voice);
  return voice;
}

/** The sound of a voice of a kit as the server makes it: the voice rendered at velocity 127 with the key of the block seed and the voice, as voiceSound gives it. */
export const kitSound = (kit, name, blockSeed, sampleRate, M, keep) => voiceSound(kitVoice(kit, name), name, blockSeed, sampleRate, M, keep);

/**
 * The sound of one voice (any source of voices) as the server makes it, in the maths M of the block that plays it (#2515): { samples, headroom }, 16-bit samples that were halved
 * `headroom` times so that a voice louder than full scale fits (twin of VoiceSound.Of). Without `keep` (VoicePeaks) such a voice is cut at full scale and the headroom is 0.
 */
export function voiceSound(voice, name, blockSeed, sampleRate, M, keep) {
  return voiceSoundOf(voice, forkKey(hash64('drums', hex(BigInt(blockSeed))), `drum-voice:${name}`), sampleRate, M, keep);
}

/** The same with the seed of the noise itself. */
export function voiceSoundOf(voice, seed, sampleRate, M, keep) {
  const rendered = renderDrumVoice(voice, 127, sampleRate, seed, M), out = new Int16Array(rendered.length);
  let headroom = 0, peak = 0;
  if (keep) for (const x of rendered) peak = Math.max(peak, Math.abs(x));
  while (headroom < 8 && peak > (1 << headroom)) headroom++;
  const scale = 1 << headroom;
  for (let i = 0; i < rendered.length; i++) out[i] = Math.max(-32768, Math.min(32767, roundEven(Math.max(-1, Math.min(1, rendered[i] / scale)) * 32767)));
  return { samples: out, headroom };
}

const LANE = /(?<![\w-])([A-Za-z][\w-]*):/g;
/** The sounds a block has of a kit: the voices of the kit and a voice for every other lane its pattern writes (the words the old built-in sound understood). */
function soundsOf(kit, params, seed, sampleRate, M, keep) {
  const sounds = new Map();
  for (const name of Object.keys(kitVoiceTexts(kit))) sounds.set(name, kitSound(kit, name, seed, sampleRate, M, keep));
  for (const name of ['pattern', 'patterns']) {
    for (const m of String(params[name] ?? '').matchAll(LANE)) {
      const lane = m[1].toLowerCase();
      if (!sounds.has(lane) && sounds.has(classify(lane))) sounds.set(lane, sounds.get(classify(lane)));
    }
  }
  return sounds;
}

/** The name a kit or folder has as a set: the Big Rusty kit is its folder of the installed packs. */
export const setName = (name) => (name === RUSTY ? RUSTY_FOLDER : /^synth:.+\.ampledrum$/i.test(name) ? name.slice(6) : name);

/** The sample folders a block names: its own kit folder and the folders of map and fallback (built-in kits are no folders). Names as setName gives them. */
export function folderNames(params, mainFolder) {
  const text = (name) => String(params[name] ?? '').trim().replace(/^"+|"+$/g, '').trim();
  const names = [];
  if (mainFolder) names.push(setName(mainFolder));
  for (const rule of text('map').split(';').map((x) => x.trim()).filter(Boolean)) {
    const target = rule.slice(rule.indexOf(':') + 1).trim().replace(/^"+|"+$/g, ''), slash = target.lastIndexOf('/');
    if (slash > 0) names.push(target.slice(0, slash));
  }
  if (text('fallback')) names.push(text('fallback'));
  // the voices of a drum-voice block (synth:name) are made from the song, not loaded; a .ampledrum file is loaded
  return [...new Set(names.map(setName).filter((n) => !isTableKit(n) && !(isSynth(n) && !isFile(n))))];
}

/** The voices of the text of a .ampledrum file, by name (lower case), as the drum-voice twin reads them: a Map of name to voice. */
export function fileVoices(text, path = 'the file') {
  const { voices, problems } = readVoiceFile(text);
  if (problems.length) throw new Error(`${path}: ${problems[0]}.`);
  return new Map(voices.map((section) => [section.label.toLowerCase(), drumVoiceOf(Object.fromEntries(section.params.map((p) => [p.name, p.value])), section.label, section.sections)]));
}

/** The source of a kit that is a block or file of voices (synth:name, a .ampledrum file) and not a sample folder. */
const isVoiceSource = (raw) => (isSynth(raw) && !isFile(raw)) || isFile(raw);

/**
 * Whether the kit of a block cannot be found (the server plays silence and says AMP1129): a synth: block that is not a drum-voice block of the song, a file that is not there.
 * context: { text, files } as kitPlay takes them.
 */
export function missingKit(kit, { text = '', files = new Map() } = {}) {
  if (!kit || !(isSynth(kit) || isFile(kit))) return false;
  return !sourcesOf(text, files).exists(kit);
}

/**
 * The hits of a take as the server makes them (drum-kit-play.mjs): { left, right, total, samplesPerBar, warnings }.
 * folderSets: a Map of folder name to its data (loadFolderData) or { voicesText } (a .ampledrum file).
 * context: { text: the song text (its drum-voice blocks), voices: the voice sections of the block, files: Map of .ampledrum path to its text or null,
 * synth: Map of 'block|pitch|frames' to the 16-bit sound of a synth block at one note, block: the name of the block, version: its ample version (else the song's) }.
 */
export function kitPlay({ kit, params, seed, sampleRate, firstBar, bars, activeBars, beatsPerBar = 4, folderSets = new Map(), context = {} }) {
  const files = new Map(context.files ?? []);
  for (const [name, data] of folderSets) if (data?.voicesText !== undefined && !files.has(name)) files.set(name, data.voicesText);
  // the choke groups of the voices (voice open { choke { group hats } }) reach across blocks: the server builds them
  if ((context.voices ?? []).some((v) => (v.sections ?? []).some((s) => s.kind === 'choke'))) throw new Error('The choke sections of the voices are built by the server.');
  const version = context.version ?? songVersionOf((context.text ?? '').split(/\r?\n/));   // the ample version of the block (an SFZ kit is stereo from 2 on)
  const sources = sourcesOf(context.text ?? '', files), overrides = sectionsOf(context.voices ?? [], version), owner = context.block ?? 'drums';
  const keep = keepsVoicePeaks(params, version);
  const M = mathOf(params, version);   // the block's maths (#2515): the voices it synthesizes play in it
  const warnings = [], warn = (text) => { if (!warnings.includes(text)) warnings.push(text); };
  const fileSets = new Map(), blockSets = new Map();
  const voiceSounds = (voices) => new Map([...voices].map(([n, v]) => [n, voiceSound(v, n, seed, sampleRate, M, keep)]));
  const pass = (channel, probe) => {
    const sets = new Map();
    const setOf = (raw) => {
      const name = setName(raw);
      if (!sets.has(name)) {
        const data = folderSets.get(name);
        if (isTableKit(name)) sets.set(name, voiceSet(name, soundsOf(name, params, seed, sampleRate, M, keep), gainQ15Wide(kitGainDb(name))));
        else if (isVoiceSource(raw) && sources.exists(raw)) {
          const key = bare(raw);
          if (!isFile(raw)) {
            if (!blockSets.has(key)) blockSets.set(key, voiceSet(name, voiceSounds(sources.voicesOf(raw, owner)), gainQ15Wide(sources.gainDbOf(raw))));
            sets.set(name, blockSets.get(key));
          } else {
            if (!fileSets.has(key)) fileSets.set(key, voiceSet(name, voiceSounds(sources.voicesOf(raw, owner)), ONE));
            sets.set(name, fileSets.get(key));
          }
        } else sets.set(name, !isVoiceSource(raw) && data ? setFromData(data, channel, version) : null);
      }
      return sets.get(name);
    };
    const known = (value) => sources.exists(value) || isTableKit(value) || (!isVoiceSource(value) && folderSets.has(setName(value)));
    const overrideSource = (voice, over) => {
      const value = over.source, name = bare(value);
      if (isSynthAtNote(value, sources.blocks)) {
        // a synth block of the song, played at one note for this lane
        const frames = over.lengthMs > 0 ? Math.trunc((over.lengthMs * sampleRate) / 1000) : Math.trunc(sampleRate / 2);
        const played = context.synth?.get(`${name}|${over.pitch ?? 60}|${frames}`);
        if (played) return { set: voiceSet(`synth ${name}`, new Map([[voice, played]]), ONE), name: voice };
        warn(`AMP1129: the kit '${value}' is not found; the lane '${voice}' plays silence.`);
        return null;
      }
      let kitValue = value, sample = voice;
      const dot = value.lastIndexOf('.'), one = kitVoiceOf(value);
      if (one) { kitValue = one.kit; sample = one.voice; }
      else if (!known(value) && dot > 0 && known(value.slice(0, dot))) { kitValue = value.slice(0, dot); sample = value.slice(dot + 1).toLowerCase(); }
      if (!known(kitValue)) { warn(`AMP1129: the kit '${value}' is not found; the lane '${voice}' plays silence.`); return null; }
      const other = setOf(kitValue);
      if (probe && other?.stereo) probe.seen = true;
      if (!other.hasVoice(sample) && !other.hasFile(sample)) throw new Error(`The sample folder '${kitValue}' has no '${sample}.wav'.`);
      return { set: other, name: sample };
    };
    return playKit({ kit: setName(kit), params, seed, sampleRate, firstBar, bars, activeBars, beatsPerBar, setOf, probe, overrides, overrideSource, placement: context.placement ?? null });
  };
  const probe = { seen: false }, first = pass(1, probe);
  for (const w of sources.warnings) warn(w);
  if (!probe.seen) return { ...first, warnings };
  // a set with stereo files: the left side of every file for the left channel, the right side for the right channel (the engine's two passes)
  const second = pass(2, { seen: false });
  return { ...first, right: second.right ?? second.left, warnings };
}

/**
 * The hits for the live chain: [{ start, voice, samples, right }], each with its gain, length and fade done. A panned take has two channels: samples is the left side of the hit
 * and right its right side (the live chain plays both), as the take of the server has them.
 */
export function kitHits(args) {
  const { left, right, total, samplesPerBar, warnings } = kitPlay(args), hits = left.map((hit, i) => ({
    start: hit.start, voice: hit.voice, samples: mixHitSamples(hit), ...(right ? { right: mixHitSamples(right[i]) } : {}),
  }));
  return { hits, total, samplesPerBar, warnings };
}

/** One take of the block as the 16-bit channels the server writes: one, or two when a voice is panned. */
export function renderKitChannels(args) {
  const { left, right, total, warnings } = kitPlay(args), mix = args.float === true ? mixHitsFloat : mixHits;   // float: ample 3, no clip
  const channels = right ? [mix(left, total), mix(right, total)] : [mix(left, total)];
  channels.warnings = warnings;
  return channels;
}

/** The first channel of renderKitChannels. */
export const renderKitDrums = (args) => renderKitChannels(args)[0];
