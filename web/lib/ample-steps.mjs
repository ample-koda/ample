// The upgrade steps of AmpleVersions as the browser applies them to the parameters of one block (AmpleVersions.ForBuild): an ample 1 song plays as 0.1.32 did.
// The drum grid and the default kit are applied where a drums block is played (playParams in drum-grid.mjs), because the grid step must run once.
import { oldRangeParams } from './old-ranges.mjs';
import { OLD_CHOICES, oldChoiceReadAs } from './old-choices.mjs';
import { blockVersion } from './drum-grid.mjs';
import { tiesRestrike } from './note-frames.mjs';

/**
 * The parameters a live chain plays for a graph node ({ tpl, hasSections, params }) of a song of `version`: its written values with the knob changes on top,
 * read through the steps (review P2-6 of #2021: every block, not only the sampler and the note effects). The steps give the same values when applied again.
 */
export const playedParams = (node, override = {}, version = 2) =>
  stepParams(node?.tpl, { ...(node?.params || {}), ...override }, { sections: Boolean(node?.hasSections), version: blockVersion(node, version) });

/**
 * True when a piano or sampler node of a song of `version` strikes every piece of a tied note again (twin of TieJoin.Restrikes): its played parameters say
 * ties restrike, which an ample 1 block without a word gets from the steps. Every browser player of a piano asks this, never the raw parameters.
 */
export const restrikesTies = (node, version) => tiesRestrike(playedParams(node, {}, version));

/** The parameters of a block of a song of `version` as the build reads them (all steps except the drum ones); a block with sections is never upgraded. */
export function stepParams(type, params, { sections = false, version = 2 } = {}) {
  if (blockVersion({ tpl: type, hasSections: sections }, version) >= 2 || !params) return params;
  let out = oldRangeParams(type, params, { sections, version });
  // a sampler, a piano and a sample-set bass with slides struck every piece of a tied note again in 0.1.32 (ample 2 joins them): the step writes ties restrike
  if ((type === 'sampler' || type === 'piano' || type === 'bass') && out.ties === undefined) out = { ...out, ties: 'restrike' };
  // a synth (and a tied slide of gm and midi-render) joined only on the exact frame in 0.1.32 (ample 2 allows TIE_JOIN_FRAMES): ties ample-legacy-v0.1.32
  if ((type === 'synth' || type === 'gm' || type === 'midi-render') && out.ties === undefined) out = { ...out, ties: 'ample-legacy-v0.1.32' };
  // an arpeggiator gave every step of a tied piece its tie mark in 0.1.32 (ample 2 takes a tied note as one held note): ties join
  if (type === 'arpeggiator' && out.ties === undefined) out = { ...out, ties: 'join' };
  // a strum and a humanize moved the piece of a tied note like any other note in 0.1.32, so it was struck again (ample 2 leaves it with its note): ties restrike
  if ((type === 'strum' || type === 'midi-humanize') && out.ties === undefined) out = { ...out, ties: 'restrike' };
  // humanize and quantize held a moved note below four beats in 0.1.32, whatever the meter
  if ((type === 'midi-humanize' || type === 'quantize') && out.meter === undefined) out = { ...out, meter: 'ample-legacy-v0.1.32' };
  // a master ended the song at its last bar in ample 1 (ample 2 lets it run on until it is quiet): the step writes tail off (AmpleVersions.KeepNoTail)
  if (type === 'master' && out.tail === undefined) out = { ...out, tail: 'off' };
  // a word a choice does not take was read as 0.1.32 read it (spec/old-choices.json); ample 2 refuses it (AMP2104)
  for (const name of Object.keys(OLD_CHOICES[type] || {})) {
    if (typeof out[name] !== 'string') continue;
    const word = out[name].trim().replace(/^"|"$/g, ''), quoted = out[name].trim().startsWith('"');
    if (!word || word.includes('(') || word.startsWith('ctl:')) continue;
    const read = oldChoiceReadAs(type, name, word, out, quoted);
    if (read !== null && read !== word) out = { ...out, [name]: read };
  }
  return out;
}
