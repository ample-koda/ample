// Making and editing the curve of a parameter: one place for the button in the panel, the menu of a knob, the mixer and the Playlist (issues 15, 30, 48). The song is written by the edit auto.set, so
// a new curve holds the value that was there, also a default, and making one changes nothing that is heard.
import { paramsWith } from './section-values.js';
import { S, edit, flat, songEdits, tplOf } from './store.js';
import { toast } from './ui.js';
import { openAutomationEditor } from './automation-editor.js';
import { CURVE_DECIMALS, isAutomation, valueNow, whyNoCurve } from '../lib/automation-model.mjs';
import { channelOf, channelText } from '../lib/mix-channels.mjs';
import { keptWhy } from '../lib/kept-values.mjs';

const nodeOf = (block) => flat().nodes.find((n) => n.id === block);
const lastBar = () => Math.max(0, ...flat().nodes.flatMap((node) => (node.parts || []).map((part) => part.at + part.length)));

/** Why this parameter can get no curve, or null when it can. */
export const noCurveReason = ({ block, name }) => { const node = nodeOf(block); return node ? whyNoCurve(tplOf(node), name) : 'This control has no block, so nothing can follow a curve.'; };
/** Why a reset of this value writes nothing, or '' (the Studio's SongDocument.WhyNoReset). */
export const keptReason = ({ block, name }) => { const node = nodeOf(block); return keptWhy(node, flat().links, name, paramsWith(node, name)); };
/** The line for the person, or ''. */
export const keptValue = (target, label) => {
  const why = target ? keptReason(target) : '';
  return !why ? '' : why === 'automation' ? `${label} has automation` : `${label} is moved by a control`;
};
/** Whether the parameter follows a curve now. */
export const hasCurve = ({ block, name }) => isAutomation(paramsWith(nodeOf(block), name)?.[name]);

/** Opens the curve editor of a parameter and writes what is chosen; undefined when it was left. */
export async function editCurve({ block, name }) {
  const node = nodeOf(block);
  if (!node) return undefined;
  const channel = node.tpl === 'mixer' || node.tpl === 'bus' ? channelOf(name) : null;
  const text = channel ? channelText(node.params, channel.kind, channel.input) : paramsWith(node, name)?.[name] ?? tplOf(node)?.parameters?.find((p) => p.name === name)?.default ?? '';
  const result = await openAutomationEditor({ type: node.tpl, name, title: `${node.title} ${name}`, text, bars: lastBar(), tempo: S.doc?.project?.tempo, block });
  if (result === undefined || result === text) return undefined;
  await edit([result === '' ? { type: 'removeParameter', block, name } : { type: 'setParameter', block, name, value: result }]);
  return result;
}

/** Puts a flat curve on a parameter at the value it has now and shows it: its row in the Playlist, or the editor when there is no such row. One step of Undo. */
export async function createCurve(target) {
  const why = noCurveReason(target);
  if (why) { toast(why); return false; }
  const node = nodeOf(target.block), now = valueNow(tplOf(node), paramsWith(node, target.name), target.name);
  // a value with more decimals than a curve holds: the editor opens on the nearest one, and only Apply writes it
  if (now === null || Math.abs(now - Number(now.toFixed(CURVE_DECIMALS))) > 1e-9) return (await editCurve(target)) !== undefined;
  if (!(await songEdits([{ type: 'auto.set', block: target.block, param: target.name }]))) return false;
  toast(`${target.name} of ${target.block} follows a curve now. It sounds the same until you draw in it.`, { label: 'Edit', run: () => editCurve(target) });
  await showCurve(target);
  return true;
}

/** Shows the curve of a parameter in the Playlist; without a Playlist the editor opens. */
export async function showCurve(target) {
  try {
    const playlist = await import('./playlist.js');
    await playlist.openPlaylist?.();
    await new Promise((done) => requestAnimationFrame(() => requestAnimationFrame(done)));
    const row = document.querySelector(`[data-automation="${CSS.escape(`${target.block}.${target.name}`)}"]`);
    if (row) { row.scrollIntoView({ block: 'nearest' }); row.classList.add('pl-auto-new'); setTimeout(() => row.classList.remove('pl-auto-new'), 1600); return; }
  } catch { /* the Playlist is off or cannot be shown: the editor has the curve too */ }
  await editCurve(target);
}

/** Takes the curve away: the default of the block applies again. */
export const removeCurve = ({ block, name }) => edit([{ type: 'removeParameter', block, name }]);
