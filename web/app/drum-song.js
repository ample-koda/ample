// What a drums block takes from the song around it: the text (its drum-voice blocks), its voice sections and a synth block played at one note. The browser plays voice sections,
// `synth:<block>` kits and kit inheritance from this, as the server does (drum-sources.mjs). @ample:drum-song
import { S } from './store.js';
import { blockVoices } from '../lib/drum-voice-file.mjs';
import { synthAtNote } from '../lib/drum-synth-sound.mjs';
import { barBeats } from '../lib/meter.mjs';
import { blockVersion, songVersion } from '../lib/drum-grid.mjs';

/** Whether a block has only voice sections (the other sections of a drums block are built by the server). */
export function onlyVoiceSections(name) {
  const block = S.doc?.blocks.find((b) => b.name === name);
  return !Array.isArray(block?.sections) || block.sections.every((s) => s.kind === 'voice');
}

/** A synth block of the song at one note (the server renders it with the seed of that block); null when the browser cannot. seedOf(block) -> the effective seed. */
async function synthSound({ block, pitch, frames }, rate, seedOf) {
  const found = S.doc?.blocks.find((b) => b.name === block && b.type === 'synth');
  if (!found) return null;
  const params = Object.fromEntries((found.parameters || []).map((q) => [q.name, q.value]));
  const withSections = Array.isArray(found.sections) && found.sections.length > 0 && S.tpl?.synth?.sections;
  const sections = withSections ? { lines: String(S.doc.text).split(/\r?\n/), header: found.line, specs: S.tpl.synth.sections } : null;
  return synthAtNote({
    block: { name: block, params, seed: withSections ? Number(await seedOf(block)) : 1, sections },
    pitch, frames, rate, beatsPerBar: barBeats(), bpm: Number(S.doc?.project?.tempo) || 120,
  });
}

/** What the kit of a drums block reads of the song: { text, block, version, voices } (version: the ample N the block is read as). */
export function drumContext(name) {
  const block = S.doc?.blocks.find((b) => b.name === name), text = String(S.doc?.text ?? '');
  const version = blockVersion({ tpl: block?.type, hasSections: Array.isArray(block?.sections) && block.sections.length > 0, ampleVersion: block?.ampleVersion }, songVersion(S.doc?.project));
  return { text, block: name, version, voices: block ? blockVoices(text, block.line).voices : [] };
}

/** The song as resolveDrums takes it: the context and synthSound. */
export const drumSong = (name, rate, seedOf) => ({ ...drumContext(name), synthSound: (request) => synthSound(request, rate, seedOf) });
