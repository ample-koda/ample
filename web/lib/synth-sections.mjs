// What is said before a plain synth becomes one with sections (issue 8). The change itself is the edit synth.sections of the server
// (docs/song-edits.md, SynthSectionEdits.cs), one step of Undo. The Studio
// says the same (SynthWindow.SectionsQuestion, SynthSectionEdits.Differs). Pure.
import { isAutomation } from './automation-model.mjs';

const MOVES = ['attack', 'decay', 'sustain', 'release', 'detune'];
const bare = (value) => String(value ?? '').trim().replace(/^"(.*)"$/s, '$1').trim();

/** What will not sound the same, in sentences; empty when only rounding differs. */
export function sectionDiffers(params = {}) {
  const said = [], moving = MOVES.filter((name) => isAutomation(bare(params[name])));
  if (bare(params.wave) === 'noise') said.push('The noise becomes white noise: it no longer follows the pitch of the note, and a low cutoff makes it softer.');
  if (moving.length) said.push(`${moving.join(', ')} ${moving.length === 1 ? 'follows a curve: it keeps' : 'follow a curve: they keep'} the first value of it.`);
  if (isAutomation(bare(params.gain))) said.push('gain follows a curve, and a synth with sections reads one number: put a Volume block behind it for the curve.');
  return said;
}
/** The question before the change. */
export const sectionsQuestion = (name, params) => [`${name} becomes a synth with sections. The sound can change a little. Undo brings the plain synth back.`, ...sectionDiffers(params)];
