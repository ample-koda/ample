// Which clip the key of the piano roll (F7) opens: the chosen clip, the clip that feeds the chosen instrument, a choice when there are more, and with nothing chosen the
// clip that was open last. Pure, no DOM. Tested in web/lib/test/roll-target.test.mjs. @ample:pianoroll-lite
import { rollConsumers } from './roll-instrument.mjs';

/** The clips that an instrument sounds, in the order of the song. */
const clipsOf = (graph, instrument) => graph.nodes.filter((node) => node.tpl === 'midi-clip'
  && rollConsumers(graph, node.id).some((found) => found.node.id === instrument));

/**
 * { kind, id, ids, why }: 'clip' (id), 'file' (a MIDI file block, id), 'choose' (ids: the clips of the instrument), 'sequencer' (id: its own channel is asked) or
 * 'none' with a sentence.
 */
export function rollTargetOf(graph, selected, last = null) {
  const node = graph.nodes.find((candidate) => candidate.id === selected);
  if (node) {
    if (node.tpl === 'midi-clip') return { kind: 'clip', id: node.id };
    if (node.tpl === 'midi') return { kind: 'file', id: node.id };
    if (node.tpl === 'sequencer') return { kind: 'sequencer', id: node.id };
    const ids = clipsOf(graph, node.id).map((clip) => clip.id);
    if (ids.length === 1) return { kind: 'clip', id: ids[0] };
    if (ids.length) return { kind: 'choose', ids };
    return { kind: 'none', why: `${node.id} plays no MIDI clip. Select a MIDI clip or an instrument that plays one.` };
  }
  const kept = graph.nodes.find((candidate) => candidate.id === last && candidate.tpl === 'midi-clip');
  return kept ? { kind: 'clip', id: kept.id } : { kind: 'none', why: 'Select a MIDI clip or an instrument first.' };
}
