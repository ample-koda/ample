// The one reading of a drum grid (plan note-tools NT11): the JavaScript twin of Ample.Language.DrumGrid (src/Ample.Language/DrumGrid.cs). The shared
// table spec-tests/drum-grid/steps.json runs both. A grid of the older kind (one character per step: x X o . and 1 to 9) reads exactly as before; a step can add
// a strength digit after x X o f (x7), a nudge (< << > >>), a chance (? or ?30%), _ per extra step of length; f is a flam, r2 to r32 a roll. @ample:drum-grid
import { CURRENT_AMPLE, explicitKit, explicitMap } from './drum-kit-names.mjs';

/** The most hits of a roll (the ratchet limit of the note pipelines, NotePipeline.MaxRatchet). */
export const MAX_ROLL = 32;
/** The most extra steps of length one hit can have. */
export const MAX_EXTRA = 16;
/** What a grid may hold, for messages (the same text as DrumGrid.Allowed). */
export const ALLOWED = 'x, X, o, the digits 1 to 9, ., f (flam), r2 to r32 (roll, r3-10 softer at every hit), a strength digit after x X o f, < > (nudge), ? or ?30% (chance), _ (longer)';

const digit = (c) => c >= '0' && c <= '9';

/** The AMPLE version this reader knows (AmpleVersions.Current). */
export const CURRENT_VERSION = CURRENT_AMPLE;
// a block with sections was written for ample 2 or later (AmpleVersions.SectionsSince): the steps of ample 1 never reach it
export const SECTIONS_SINCE = 2;
/** The first AMPLE version in which a digit right after x X o f is the strength of that step (DrumGrid.StrengthSince); before it, x7 is two steps. */
export const STRENGTH_SINCE = 2;

/** The level character of a step as the older grids write it: the strength digit, else the base, where a flam and a roll are a plain hit (x). */
export const levelOf = (step) => (step.strength >= 0 ? String(step.strength) : step.base === 'f' || step.base === 'r' ? 'x' : step.base);

function one(s, start, version) {
  let i = start;
  const c = s[i++];
  if (c === '.') return { step: { text: '.', base: '.', strength: -1, nudge: 0, roll: 0, chance: 0, extra: 0, rollStep: 0 }, end: i };
  let strength = -1, roll = 0, rollStep = 0;
  if (c === 'x' || c === 'X' || c === 'o' || c === 'f') {
    if (version >= STRENGTH_SINCE && i < s.length && digit(s[i])) strength = Number(s[i++]);
  } else if (c === 'r') {
    const from = i;
    while (i < s.length && digit(s[i]) && i - from < 2) i++;
    roll = i > from ? Number(s.slice(from, i)) : 0;
    if (i === from || roll < 2 || roll > MAX_ROLL) return { error: `a roll is r2 to r${MAX_ROLL} (found '${s.slice(start, i)}')` };
    if (s[i] === '+' || s[i] === '-') {
      // the velocity of every next hit of the roll: r3-10 gets softer, r3+10 louder (ratchet(n, velocity=) of the note pipelines)
      const sign = s[i] === '-' ? -1 : 1, at = ++i;
      while (i < s.length && digit(s[i]) && i - at < 3) i++;
      rollStep = i > at ? Number(s.slice(at, i)) : -1;
      if (i === at || rollStep > 100) return { error: `the velocity step of a roll is -100 to +100, like r3-10 (found '${s.slice(start, i)}')` };
      rollStep *= sign;
    }
  } else if (!(c >= '1' && c <= '9')) {
    return { error: `'${c}' is not a step; a grid may hold ${ALLOWED}` };
  }
  let nudge = 0, chance = 0, extra = 0, nudged = false, chanced = false;
  while (i < s.length) {
    const m = s[i];
    if (m === '<' || m === '>') {
      if (nudged) return { error: `a step has one nudge of at most two < or > (found '${s.slice(start, i + 1)}')` };
      nudged = true;
      const sign = m === '<' ? -1 : 1;
      nudge = sign;
      i++;
      if (i < s.length && s[i] === m) { nudge = 2 * sign; i++; }
    } else if (m === '?') {
      if (chanced) return { error: `a step has one ? (found '${s.slice(start, i + 1)}')` };
      chanced = true;
      i++;
      const from = i;
      while (i < s.length && digit(s[i]) && i - from < 3) i++;
      chance = 50;
      if (i > from || s[i] === '%') {
        // the owner's rule: a chance is written with its percent sign (x?30%); x? alone is 50 %
        if (s[i] !== '%') return { error: `a chance is written with a percent sign, like x?${s.slice(from, i)}% (found '${s.slice(start, i)}')` };
        i++;
        chance = i - 1 > from ? Number(s.slice(from, i - 1)) : 0;
        if (chance < 1 || chance > 100) return { error: `a chance is ?1% to ?100% (found '${s.slice(start, i)}')` };
      }
    } else if (m === '_') {
      if (++extra > MAX_EXTRA) return { error: `a hit lasts at most ${MAX_EXTRA} steps longer` };
      i++;
    } else break;
  }
  return { step: { text: s.slice(start, i), base: c, strength, nudge, roll, chance, extra, rollStep }, end: i };
}

/** Reads a grid strictly: { steps, error } (steps null when it cannot be read). version is the AMPLE version of the song. */
export function parseGrid(text, version = CURRENT_VERSION) {
  const s = String(text ?? ''), steps = [];
  for (let i = 0; i < s.length;) {
    const r = one(s, i, version);
    if (r.error) return { steps: null, error: r.error };
    steps.push(r.step);
    i = r.end;
  }
  return { steps, error: null };
}

/** Reads a grid the way the built-in sound does: a character that is not a step is a rest of one step. */
export function parseGridLenient(text, version = CURRENT_VERSION) {
  const s = String(text ?? ''), steps = [];
  for (let i = 0; i < s.length;) {
    const r = one(s, i, version);
    // the character on its own, as the older grids read it: a step when it is one, else a rest
    if (r.error) { steps.push({ text: s[i], base: /[xXo1-9]/.test(s[i]) ? s[i] : '.', strength: -1, nudge: 0, roll: 0, chance: 0, extra: 0, rollStep: 0 }); i++; continue; }
    steps.push(r.step);
    i = r.end;
  }
  return steps;
}

/**
 * Writes a grid an editor changed back as text: cells[i] is the level character the editor shows and may have changed; a cell that still shows the level of its
 * original step keeps the original text (x?30% stays x?30%), a changed cell is written as the new character. So editing one step never drops or normalises
 * another. tokens are the texts of the original steps (index i), or missing for a step the editor added.
 */
export function mergeGrid(cells, tokens, version = CURRENT_VERSION) {
  let out = '';
  for (let i = 0; i < cells.length; i++) {
    const token = tokens?.[i];
    const original = token ? parseGridLenient(token, version)[0] : null;
    const piece = original && original.text === token && levelOf(original) === cells[i] ? token : cells[i];
    // from ample 2 a digit right after x X o f is its strength: a step that starts with a digit there is written x and the digit (the same level)
    if (version >= STRENGTH_SINCE && HIT_END.includes(out.slice(-1)) && out.length > 0 && digit(piece[0])) out += 'x';
    out += piece;
  }
  return out;
}

const HIT_END = ['x', 'X', 'o', 'f'];
// a voice and its grid, as the parser's check finds them (DrumGrid.LaneGrid)
const LANE_GRID = /([A-Za-z][\w-]*):([xXo0-9.fr<>?_%+-]+)/g;

/**
 * Writes the grids of a pattern or patterns value of an AMPLE 1 song for AMPLE 2, with the same steps and levels: a digit right after x X o f was a step of its
 * own and becomes x and the digit (x7 becomes xx7). The twin of DrumGrid.UpgradeGrids.
 */
export function upgradeGrids(value) {
  return String(value ?? '').replace(LANE_GRID, (_, voice, grid) => voice + ':' + upgradeSteps(grid));
}

function upgradeSteps(grid) {
  let out = '';
  for (let i = 0; i < grid.length; i++) {
    if (i > 0 && digit(grid[i]) && HIT_END.includes(grid[i - 1])) out += 'x';
    out += grid[i];
  }
  return out;
}

// grid("...") in a voice line (DrumGrid.GridCall)
const GRID_CALL = /(\bgrid[ \t]*\([ \t]*")([^"]*)"/g;

/** Writes the grids of a voice line (hat = grid("x7..")) of an AMPLE 1 song for AMPLE 2: the twin of DrumGrid.UpgradeVoiceLine. */
export const upgradeVoiceLine = (value) => String(value ?? '').replace(GRID_CALL, (_, head, grid) => head + upgradeSteps(grid) + '"');

/** The version a song is read as: its `ample N`, or 1 when it states none (AmpleVersions.Of). project is the composition line of the document model. */
export const songVersion = (project) => Number(project?.ample ?? project?.Ample) || 1;
/** Whether the song asks for float takes (takes float on the composition line). */
export const songFloatTakes = (project) => (project?.floatTakes ?? project?.FloatTakes) === true;

/**
 * The version a block is read as (AmpleVersions.OfBlock): in 0.1.32 only trim had sections, so a block with sections was written after it and is read as
 * the current version; the steps of ample 1 never apply to it. A block written in a module or component file follows that file's own version (ampleVersion).
 * node is a graph node ({ tpl, hasSections, ampleVersion }).
 */
export const blockVersion = (node, version) => {
  const written = Math.max(node?.ampleVersion ?? version, TYPE_SINCE[node?.tpl] ?? 0, node?.hasVoiceOptions ? VOICE_OPTIONS_SINCE : 0);
  return node?.hasSections && node.tpl !== 'trim' ? Math.max(SECTIONS_SINCE, written) : written;
};

/** The block types that came with a later version: read as at least that version in every song (AmpleVersions.TypeSince). */
export const TYPE_SINCE = { __proto__: null, tracker: 4, opl: 4 };

/** The version a synth or sampler with one of the voice options is read as at least (VoiceOptions.Since). */
export const VOICE_OPTIONS_SINCE = 4;
/** Their names in the voice section (VoiceOptions.Names; a test compares the two). */
export const VOICE_OPTIONS = new Set(['new-note', 'duplicate', 'duplicate-action', 'fade-out', 'tuning', 'tuning-root']);

/**
 * Whether a synth or sampler writes one of the options that came with ample 4 (twin of VoiceOptions.Has): a sustain-loop section, or an option of its voice section.
 * sections: as read from the text (params) or as the server sends them (parameters).
 */
export const hasVoiceOptions = (type, sections) => (type === 'synth' || type === 'sampler')
  && (sections ?? []).some((s) => s.kind === 'sustain-loop' || (s.kind === 'voice' && (s.params ?? s.parameters ?? []).some((p) => VOICE_OPTIONS.has(p.name))));

/** The version a synth or sampler of a song text is read as, from its sections as read. */
export const voiceVersion = (type, sections, songVersion) => blockVersion({ tpl: type, hasSections: (sections ?? []).length > 0, hasVoiceOptions: hasVoiceOptions(type, sections) }, songVersion);

/**
 * The parameters of a drums block as the build reads them (AmpleVersions.ForBuild): before ample 2 the grids of pattern and patterns are carried to ample 2,
 * and a block that names no kit and no set gets the kit it played in ample 1 (the sound of 0.1.32); a kit leaves out the names a voice gives itself
 * in choke (crash:crash), which ample 1 skipped there (the old sound cut them). Before ample 4 a kit without a name gets the name that version played.
 */
export function playParams(params, version) {
  if (!params) return params;
  return keepKitNames(version >= STRENGTH_SINCE ? params : gridParams(params), version);
}

// the names of the kits that the song's own version played, written out: classic in ample 1 (AmpleVersions.KeepClassicKitNames), 909 modern in ample 2 and 3 (KitDefaults.Keep)
function keepKitNames(params, version) {
  if (version >= CURRENT_AMPLE) return params;
  const names = { kit: explicitKit, fallback: explicitKit, map: explicitMap }, changed = {};
  for (const [name, write] of Object.entries(names)) {
    if (typeof params[name] !== 'string') continue;
    const value = write(params[name], version);
    if (value !== params[name]) changed[name] = value;
  }
  return Object.keys(changed).length > 0 ? { ...params, ...changed } : params;
}

function gridParams(params) {
  const out = { ...params };
  for (const name of ['pattern', 'patterns']) if (typeof out[name] === 'string') out[name] = upgradeGrids(out[name]);
  for (const [name, value] of Object.entries(out)) if (typeof value === 'string' && /^\s*=/.test(value)) out[name] = upgradeVoiceLine(value);
  if (out.kit === undefined && out.set === undefined) out.kit = LEGACY_KIT;
  const kit = String(out.kit ?? '').trim().replace(/^"|"$/g, '').trim();
  const oldSound = out.set === undefined && (kit === '' || LEGACY_KITS.includes(kit));
  if (!oldSound && typeof out.choke === 'string') out.choke = chokeWithoutSelf(out.choke);
  return out;
}

/**
 * The choke text without the names a voice gives itself (crash:crash,ride becomes crash:ride); a rule left with no closer goes, a rule without a colon
 * stays; the same text when nothing is left out, "" when no rule is left (DrumChoke.WithoutSelf).
 */
export function chokeWithoutSelf(value) {
  const trimmed = String(value).trim(), quoted = trimmed.length >= 2 && trimmed.startsWith('"') && trimmed.endsWith('"');
  const kept = [];
  let changed = false;
  for (const rule of trimmed.replace(/^"+|"+$/g, '').split(';').map((x) => x.trim()).filter(Boolean)) {
    const colon = rule.indexOf(':');
    if (colon <= 0) { kept.push(rule); continue; }
    const voice = rule.slice(0, colon).trim(), closers = rule.slice(colon + 1).split(',').map((x) => x.trim()).filter(Boolean);
    const others = closers.filter((c) => c.toLowerCase() !== voice.toLowerCase() && c.toLowerCase() !== 'self');
    if (others.length === closers.length) { kept.push(rule); continue; }
    changed = true;
    if (others.length) kept.push(voice + ':' + others.join(','));
  }
  if (!changed) return value;
  const joined = kept.join('; ');
  return joined === '' ? '""' : quoted ? '"' + joined + '"' : joined;
}

/** The kit of the drums sound of 0.1.32 (DrumKitCatalog.Legacy). */
export const LEGACY_KIT = 'ample-legacy-v0.1.32';

/** The kits that mean the drums sound of 0.1.32 (DrumKitCatalog.Legacy and LegacySpellings). */
export const LEGACY_KITS = ['builtin', 'kit/tape', LEGACY_KIT];


/** Whether every block with a float path keeps float takes (ample 3 without takes 16 and without the legacy word). */
export const songFloatAll = (project) => (project?.floatAll ?? project?.FloatAll) === true;
