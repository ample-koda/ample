// Where the voices of a drums block come from, as the server reads them (DrumKitSources, DrumSections): `kit synth:<drum-voice block>`, `kit synth:<file.ampledrum>`, a drum-voice
// block that starts from a kit (`kit 808`) and overrides some voices, and the `voice <lane> { source gain pan note length }` sections of a drums block. Pure: the song text and the
// text of the files come in, the voices go out. The refusals carry the codes of the server (AMP5353 loop, AMP5354 too deep, AMP5351 not made of voices). @ample:drum-sources
import { blockVoices, isPath, readVoiceFile } from './drum-voice-file.mjs';
import { isTableKit, kitVoiceTexts, kitGainDb, explicitKit, explicitSource, CURRENT_AMPLE } from './drum-kit-names.mjs';
import { drumVoiceOf } from './drum-voice.mjs';
import { hundredths } from './drum-kit-play.mjs';
import { noteOf } from './drum-sample-set.mjs';
import { songVersionOf } from './statements.mjs';

export const SYNTH = 'synth:', MAX_DEPTH = 8, MAX_FILES = 32, MAX_LENGTH_MS = 10_000, PAN_RANGE = 32;
const unquote = (text) => String(text ?? '').trim().replace(/^"+|"+$/g, '').trim();
// a type and a name, then what may stand before the brace: its places (`at 1 for 4`), never a text or a comment
const HEADER = /^\s*([A-Za-z][\w-]*)\s+([A-Za-z0-9][\w.-]*)(?:\s[^{}"#]*)?\{/;

export const isSynth = (value) => String(value).startsWith(SYNTH);
export const bare = (value) => (isSynth(value) ? String(value).slice(SYNTH.length).trim() : String(value).trim());
export const isFile = (value) => isPath(bare(value));
export const isBuiltIn = (value) => isTableKit(value);

/** The voices of a section read as the drum-voice twin reads them. */
export const specOf = (section) => drumVoiceOf(Object.fromEntries(section.params.map((p) => [p.name, p.value])), section.label, section.sections);

/**
 * The blocks of a song text by name and type: { name, type, header (0-based line) }, the first of a name wins (a block of the same name later is the engine's error, not ours).
 * A `drum-voice` block also has its kit, its file and its voice sections.
 */
export function songBlocks(text) {
  const lines = String(text ?? '').replace(/\r\n/g, '\n').split('\n'), found = new Map();
  for (let i = 0; i < lines.length; i++) {
    const m = HEADER.exec(lines[i]);
    if (!m || /^\s/.test(lines[i]) || found.has(m[2])) continue;
    const block = { name: m[2], type: m[1], header: i };
    if (m[1] === 'drum-voice' || m[1] === 'drums') {
      const { voices, file, close, lines: inside } = blockVoices(text, i), kit = inside.slice(i + 1, close).findLast((l, k) => /^\s*kit\s/.test(l)
        && !voices.some((v) => i + 1 + k >= v.line && i + 1 + k <= v.closeLine));
      Object.assign(block, { voices, file: file ? file.value : '', kit: kit ? unquote(kit.trim().slice(3)) : '' });
    }
    found.set(m[2], block);
  }
  return found;
}

/**
 * The `voice` sections of a drums block as DrumSections.Of reads them: a Map of lane (lower case) to { source, gainCentiDb, pan, pitch, lengthMs }.
 * version: the ample version of the block, for the kit a source names without a name (KitDefaults.Keep).
 */
export function sectionsOf(voices, version = CURRENT_AMPLE) {
  const found = new Map();
  for (const s of voices) {
    if (s.label == null) continue;
    const text = (name) => unquote(s.params.findLast((p) => p.name === name)?.value);
    const note = text('note');
    let pitch = null;
    if (note) {
      pitch = noteOf(note.toLowerCase()) ?? (/^\d+$/.test(note) && Number(note) <= 127 ? Number(note) : null);
      if (pitch === null) throw new Error(`AMP5351: voice ${s.label}: the note '${note}' is not a note name (C5, F#3) or a number from 0 to 127.`);
    }
    found.set(s.label.toLowerCase(), {
      source: version < CURRENT_AMPLE ? explicitSource(text('source'), Math.max(2, version)) : text('source'),   // a block with sections reads as ample 2 or later
      gainCentiDb: Math.max(-2400, Math.min(1200, hundredths(text('gain'), 0))),
      pan: Math.max(-PAN_RANGE * 100, Math.min(PAN_RANGE * 100, hundredths(text('pan'), 0))),
      pitch,
      lengthMs: Math.max(0, Math.min(MAX_LENGTH_MS, Math.trunc(hundredths(text('length'), 0) / 100))),
    });
  }
  return found;
}

/** The .ampledrum paths a drums block can need: its kit, map, fallback, voice sources and those of the drum-voice blocks of the song (at most MAX_FILES, in order of appearance). */
export function neededFiles(text, params, voices) {
  const found = new Set(), add = (value) => { for (const m of String(value ?? '').matchAll(/[^\s"';:,]+\.ampledrum/gi)) if (isPath(m[0]) && found.size < MAX_FILES) found.add(m[0]); };
  for (const name of ['kit', 'map', 'fallback']) add(params[name]);
  for (const s of voices) for (const p of s.params) if (p.name === 'source') add(p.value);
  for (const b of songBlocks(text).values()) if (b.type === 'drum-voice') { add(b.kit); add(b.file); for (const s of b.voices) for (const p of s.params) if (p.name === 'source') add(p.value); }
  return [...found];
}

/**
 * Whether a voice source is a synth block of the song played at a note: synth:<name> where name is no drum-voice block and no file, and not <block or file>.<voice>
 * (that takes a voice of the block or file). blocks: the drum-voice blocks by name.
 */
export function isSynthAtNote(value, blocks) {
  const name = bare(value);
  if (!isSynth(value) || isFile(value) || blocks.has(name)) return false;
  const dot = name.lastIndexOf('.');
  return !(dot > 0 && (blocks.has(name.slice(0, dot)) || isPath(name.slice(0, dot))));
}

/** The synth sounds a drums block asks for: [{ block, pitch, frames }] for the sections that play a synth block of the song at a note (not a drum-voice block, not a file). */
export function synthRequests(text, voices, rate) {
  const blocks = new Map([...songBlocks(text)].filter(([, b]) => b.type === 'drum-voice')), found = [];
  for (const [lane, over] of sectionsOf(voices)) {
    if (!over.source || !isSynthAtNote(over.source, blocks)) continue;
    const frames = over.lengthMs > 0 ? Math.trunc((over.lengthMs * rate) / 1000) : Math.trunc(rate / 2);
    found.push({ lane, block: bare(over.source), pitch: over.pitch ?? 60, frames });
  }
  return found;
}

/** Everything the voices of a song come from: drum-voice blocks (by name) and the text of the files (null when a file is not there). */
export function sourcesOf(text, files = new Map()) {
  const blocks = new Map([...songBlocks(text)].filter(([, b]) => b.type === 'drum-voice')), read = new Map();
  // a kit without a name is the one the song's version played (AmpleVersions.KeepClassicKitNames, KitDefaults.Keep); a block with sections reads as ample 2 or later
  const version = songVersionOf(String(text ?? '').split(/\r?\n/));
  if (version < CURRENT_AMPLE) for (const b of blocks.values()) if (b.kit) b.kit = explicitKit(b.kit, b.voices.length > 0 ? Math.max(2, version) : version);
  const fileVoices = (path) => {
    if (!read.has(path)) {
      const { voices, problems } = readVoiceFile(files.get(path));
      if (problems.length) throw new Error(`AMP5351: ${path}, ${problems[0]}.`);
      read.set(path, new Map(voices.map((s) => [s.label.toLowerCase(), specOf(s)])));
    }
    return read.get(path);
  };
  const fileThere = (path) => files.get(path) !== undefined && files.get(path) !== null;
  const warnings = [];

  /** The voices of a block: its kit, then its file, then its own sections (a later one wins). */
  function ofBlock(block, chain) {
    const voices = new Map();
    if (block.kit) {
      if (!(isBuiltIn(block.kit) || isSynth(block.kit) || isPath(block.kit))) {
        throw new Error(`AMP5351: ${block.name}: the kit ${block.kit} is not made of voices (use a built-in kit, a .ampledrum file or synth:<drum-voice block>).`);
      }
      for (const [n, v] of resolve(block.kit, chain)) voices.set(n, v);
    }
    if (block.file) {
      if (!fileThere(block.file)) throw new Error(`AMP5351: ${block.name}: the file ${block.file} is not there.`);
      for (const [n, v] of fileVoices(block.file)) voices.set(n, v);
    }
    for (const s of block.voices) if (s.label != null) voices.set(s.label.toLowerCase(), specOf(s));
    return voices;
  }

  function resolve(value, chain) {
    if (chain.length > MAX_DEPTH) throw new Error(`AMP5354: ${chain[0]}: the kits start from each other more than ${MAX_DEPTH} deep (${chain.slice(0, MAX_DEPTH + 1).join(' -> ')} ...).`);
    if (isBuiltIn(value)) return new Map(Object.keys(kitVoiceTexts(value)).map((n) => [n, kitVoiceSpec(value, n)]));
    const name = bare(value);
    if (isPath(name)) {
      if (!fileThere(name)) { warnings.push(`AMP1129: the kit '${value}' is not found; its voices are left out.`); return new Map(); }
      return fileVoices(name);
    }
    const other = blocks.get(name);
    if (!other) { warnings.push(`AMP1129: the kit '${value}' is not found; its voices are left out.`); return new Map(); }
    if (chain.includes(name)) throw new Error(`AMP5353: ${chain[0]}: the kits start from each other in a loop (${[...chain, name].join(' -> ')}).`);
    return ofBlock(other, [...chain, name]);
  }

  return {
    warnings,
    blocks,
    /** Whether a source can be found: a built-in kit, a file that is there, or a drum-voice block of the song. */
    exists: (value) => isBuiltIn(value) || (isFile(value) ? fileThere(bare(value)) : isSynth(value) && blocks.has(bare(value))),
    /** The voices of a source (a built-in kit, a file or synth:name) as a Map of name to voice. */
    voicesOf: (value, owner) => resolve(value, [owner]),
    /** The gain of the built-in kit a source starts from, in dB (DrumKitSources.GainDbOf). */
    gainDbOf(value) {
      let current = value;
      for (let depth = 0; depth <= MAX_DEPTH; depth++) {
        if (isBuiltIn(current)) return kitGainDb(current);
        const other = blocks.get(bare(current));
        if (!other || !other.kit) return 0;
        current = other.kit;
      }
      return 0;
    },
  };
}

const specCache = new Map();
function kitVoiceSpec(kit, name) {
  const key = `${kit}/${name}`;
  if (!specCache.has(key)) {
    const { voices, problems } = readVoiceFile(`voice ${name} {\n${kitVoiceTexts(kit)[name]}\n}`);
    if (problems.length) throw new Error(`AMP5351: The built-in drum kit ${kit}: ${problems[0]}.`);
    specCache.set(key, specOf(voices[0]));
  }
  return specCache.get(key);
}

/** The sample folders the voice sections may name: the source as written and without its last .sample (a folder, or a kit with a sample name behind it). */
export function sectionFolders(voices) {
  const found = [];
  for (const { source } of sectionsOf(voices).values()) {
    for (const name of [source, source.includes('.') ? source.slice(0, source.lastIndexOf('.')) : '']) {
      if (name && !isSynth(name) && !isFile(name) && !isBuiltIn(name) && !found.includes(name)) found.push(name);
    }
  }
  return found;
}

// the song of a vector: its other blocks, then the drums block with its lines and voice sections (as tools/gen-dsp-vectors.mjs writes it)
export function songOf(vector) {
  const lines = Object.entries(vector.params).filter(([k]) => k !== 'tempo').map(([k, v]) => '  ' + k + ' ' + v);
  return `composition "vec" { ample ${vector.ample ?? CURRENT_AMPLE} }\n\n` + (vector.blocks ?? []).map((b) => b + '\n\n').join('')
    + 'drums fx {\n  kit ' + vector.kit + '\n' + [...lines, ...(vector.sections ?? []).map((l) => '  ' + l)].join('\n') + '\n}\n';
}

