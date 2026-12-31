// The names and versions of the built-in kits (kit 808 classic, kit 808 modern { version 2 }, kit 808 { crash classic }): twin of DrumKitCatalog.Reference,
// DrumKitCatalog.Explicit (src/Ample.Language/DrumKitNames.cs) and DrumKits.TableOf. The table is spec/drum-kits.json (node tools/gen-drum-kits.mjs).
import { KIT_VOICES, KIT_GAIN_DB, KIT_NAMES_TABLE, KIT_NAME_VOICES } from './drum-kits-table.mjs';

/** The ample N this AMPLE builds (AmpleVersions.Current): the build reads every block as that one, an older song is carried by its steps. */
export const CURRENT_AMPLE = 4;
export const UNKNOWN_CHOICE_CODE = 'AMP1149';

/** The built-in kit a value starts with (808 for "808 classic"), or null. */
export function tableKitOf(value) {
  const text = String(value ?? '').trim(), m = /^[^\s{]*/.exec(text)[0];
  return Object.hasOwn(KIT_NAMES_TABLE, m) ? m : null;
}

/** Whether a value names a built-in kit made of voices, whatever names and versions follow. */
export const isTableKit = (value) => tableKitOf(value) !== null;

/** One voice of a built-in kit as a source names it (909.kick, 909 modern.kick): { kit, voice }, or null (DrumKitCatalog.VoiceOf). */
export function kitVoiceOf(value) {
  const text = String(value ?? ''), dot = text.lastIndexOf('.'), kit = dot > 0 ? tableKitOf(text.slice(0, dot)) : null;
  if (kit === null) return null;
  const voice = text.slice(dot + 1).trim().toLowerCase();
  return KIT_NAMES_TABLE[kit].voices.includes(voice) ? { kit: text.slice(0, dot), voice } : null;
}

const defaultName = (table, ample) => (table.byAmple.findLast(([n]) => n <= ample) ?? table.byAmple[0])[1];
const versionsOf = (table, name) => table.names.find(([n]) => n === name)?.[1] ?? null;
function defaultVersion(table, name, ample) {
  const versions = versionsOf(table, name);
  return (versions.findLast(([, n]) => n !== null && n <= ample) ?? versions[0])[0];
}

function choose(what, table, name, version, ample, inherit, warnings) {
  const known = table.names.map(([n]) => n).join(', '), fallbackName = inherit?.name ?? defaultName(table, ample);
  if (name !== null && versionsOf(table, name) === null) {
    warnings.push(`${UNKNOWN_CHOICE_CODE}: kit ${what}: no name "${name}" (known: ${known}); plays ${fallbackName}.`);
    name = null;
  }
  if (name === null && version !== null) {
    const having = table.names.filter(([, vs]) => vs.some(([v]) => v === version)).map(([n]) => n);
    if (having.length === 1) name = having[0];
  }
  if (name === null && version === null && inherit) return inherit;
  name ??= fallbackName;
  const fallbackVersion = inherit && inherit.name === name ? inherit.version : defaultVersion(table, name, ample);
  if (version !== null && versionsOf(table, name).every(([v]) => v !== version)) {
    const versions = versionsOf(table, name).map(([v]) => v).join(', ');
    warnings.push(`${UNKNOWN_CHOICE_CODE}: kit ${what}: ${name} has no version "${version}" (known: ${versions}); plays version ${fallbackVersion}.`);
    version = null;
  }
  return { name, version: version ?? fallbackVersion };
}

/**
 * A kit reference for a song of ample N: { kit, choice: { name, version }, voices: [[voice, choice]], warnings, key }, or null when the value is no built-in kit
 * made of voices (DrumKitCatalog.Reference).
 */
export function kitReference(value, ample = CURRENT_AMPLE) {
  const kit = tableKitOf(value);
  if (kit === null) return null;
  const table = KIT_NAMES_TABLE[kit], warnings = [];
  const text = String(value).trim(), tokens = (text.match(/[{}]|[^\s{};]+/g) ?? []).slice(1);
  let at = 0, bad = false, version = null;
  const next = () => (at < tokens.length ? tokens[at] : null), isWord = (t) => t !== null && t !== '{' && t !== '}';
  let name = isWord(next()) ? tokens[at++] : null;
  let voices = [];
  const braced = () => {
    if (next() !== '{') return null;
    at++;
    let found = null;
    if (next() === 'version' && at + 1 < tokens.length && isWord(tokens[at + 1])) { found = tokens[at + 1]; at += 2; }
    if (next() !== '}' || found === null) return '';
    at++;
    return found;
  };
  if (next() === '{') {
    at++;
    while (!bad && next() !== null && next() !== '}') {
      const t = next();
      if (!isWord(t)) { bad = true; break; }
      at++;
      if (t === 'version') {
        if (!isWord(next())) bad = true;
        else version = tokens[at++];
        continue;
      }
      const voiceName = isWord(next()) && next() !== 'version' && !table.voices.includes(next()) ? tokens[at++] : null;
      const voiceVersion = braced();
      if (voiceVersion === '') bad = true;
      voices.push([t, voiceName, voiceVersion]);
    }
    if (next() !== '}') bad = true;
    else at++;
  }
  if (at < tokens.length) bad = true;
  if (bad) {
    warnings.push(`${UNKNOWN_CHOICE_CODE}: kit ${kit}: "${text}" cannot be read (write ${kit} <name> { version <value>  <voice> <name> }); plays ${kit} ${defaultName(table, ample)}.`);
    name = null; version = null; voices = [];
  }
  const choice = choose(kit, table, name, version, ample, null, warnings);
  let chosen = [];
  for (const [voice, voiceName, voiceVersion] of voices) {
    if (!table.voices.includes(voice)) {
      warnings.push(`${UNKNOWN_CHOICE_CODE}: kit ${kit} has no voice "${voice}" (known: ${table.voices.join(', ')}).`);
      continue;
    }
    chosen = chosen.filter(([v]) => v !== voice);
    chosen.push([voice, choose(`${kit} ${voice}`, table, voiceName, voiceVersion, ample, choice, warnings)]);
  }
  chosen.sort((a, b) => table.voices.indexOf(a[0]) - table.voices.indexOf(b[0]));
  const key = `${kit} ${choice.name} ${choice.version}` + chosen.map(([v, c]) => `|${v} ${c.name} ${c.version}`).join('');
  return { kit, choice, voices: chosen, warnings, key };
}

/** The voice texts of a kit reference in table order (DrumKits.TableOf), or undefined when the value is no built-in kit. */
export function kitVoiceTexts(value) {
  const ref = kitReference(value);
  if (!ref) return undefined;
  const named = KIT_NAME_VOICES[ref.kit], out = {};
  for (const [voice, text] of Object.entries(KIT_VOICES[ref.kit])) {
    const choice = ref.voices.find(([v]) => v === voice)?.[1] ?? ref.choice;
    out[voice] = named[`${choice.name} ${choice.version}`][voice] ?? text;
  }
  return out;
}

/** The gain of the kit a reference names in dB (DrumKits.GainOf). */
export const kitGainDb = (value) => KIT_GAIN_DB[tableKitOf(value)] ?? 0;

const AS_WRITTEN_UP_TO = 3;   // DrumKitCatalog.AsWrittenUpTo
// a reference with every name written, and a version where it is not the one of the name now
function kitText({ kit, choice, voices }) {
  const table = KIT_NAMES_TABLE[kit], plain = (c) => c.version === defaultVersion(table, c.name, CURRENT_AMPLE);
  const inside = [...(plain(choice) ? [] : [`version ${choice.version}`]), ...voices.map(([v, c]) => `${v} ${c.name}${plain(c) ? '' : ` { version ${c.version} }`}`)].join('  ');
  return `${kit} ${choice.name}${inside ? ` { ${inside} }` : ''}`;
}

/** The value an ample N block meant, written out for the current version (DrumKitCatalog.Explicit); any other value as it is. */
export function explicitKit(value, ample) {
  const raw = String(value), bare = raw.trim().replace(/^"|"$/g, '').trim(), kit = tableKitOf(bare);
  if (kit === null) return value;
  const then = kitReference(bare, ample), now = kitReference(bare);
  if (then.warnings.length > 0) {
    // a text that no version can read whole was left as it is, so it played the default of ample 3: that sound is written out when ample 4 has another
    const played = kitReference(bare, AS_WRITTEN_UP_TO);
    return played.key === now.key ? value : raw.replace(bare, kitText(played));
  }
  if (then.key === now.key) return value;
  const rest = bare.slice(kit.length).trimStart();
  if (rest.length > 0 && rest[0] !== '{') return value;
  let written = `${kit} ${then.choice.name}`;
  if (then.choice.version !== defaultVersion(KIT_NAMES_TABLE[kit], then.choice.name, CURRENT_AMPLE) && !rest.includes('version')) {
    written += ` { version ${then.choice.version} }`;
  }
  return raw.replace(bare, written + (rest.length > 0 ? ` ${rest}` : ''));
}

/** The source of a voice section of an ample N drums block with the name its kit played written out (DrumKitCatalog.ExplicitSource). */
export function explicitSource(value, ample) {
  const one = kitVoiceOf(value);
  return one ? `${explicitKit(one.kit, ample)}.${one.voice}` : explicitKit(value, ample);
}

/** A voice map of an ample N drums block (kick:808/kick; crash:909/crash) with each kit folder written out (DrumKitCatalog.ExplicitMap). */
export function explicitMap(value, ample) {
  return String(value).split(';').map((rule) => {
    const colon = rule.indexOf(':'), slash = rule.lastIndexOf('/');
    return colon <= 0 || slash <= colon ? rule : rule.slice(0, colon + 1) + explicitKit(rule.slice(colon + 1, slash), ample) + rule.slice(slash);
  }).join(';');
}
