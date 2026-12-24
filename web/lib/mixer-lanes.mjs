// The lanes of a mixer or a bus as the Mixer shows them: what feeds an input, the effects and the sends on the way, and what can drive a sidechain.
// Pure: a graph ({ nodes, links } of graph.js) goes in. The native Studio reads the same with src/Ample.Language/MixerLanes.cs; spec-tests/twins/mixer-lanes.json
// holds them together. A change is an edit of the server: chain.*, send.level and key.set (docs/song-edits.md).

const NOT_EFFECT = new Set(['mixer', 'bus', 'master', 'send', 'volume']);
const OFF_DB = -60;
const MOST_INPUTS = 16;
const items = (value, fallback) => String(value || fallback).replace(/^"|"$/g, '').trim().split(/\s+/);
const audioInput = (node) => (node.ins ?? []).findIndex(([name, type]) => type === 'audio' && name !== 'key');
const isEffect = (node) => !NOT_EFFECT.has(node.tpl) && audioInput(node) >= 0 && node.outs?.some(([, type]) => type === 'audio');

/** How many inputs a mixer or a bus has. */
import { channelText, firstCurveValue, isChannelCurve } from './mix-channels.mjs';
export const laneCount = (node) => Math.max(2, Math.min(MOST_INPUTS, Math.round(Number(String(node.params.inputs ?? '4').replace(/"/g, ''))) || 4));

/**
 * One input of a mixer, followed back to the block that makes the sound: { link, source, chain, sends, into, straight }. `chain` holds the effects and `sends` the
 * sends from the source towards the mixer, `into` is the input that the last effect feeds (of the mixer, or of the first send), and `straight` is false when a
 * send sits between two effects. Null when nothing is connected.
 */
export function laneOf(graph, mixerId, index) {
  const link = graph.links.find((l) => l.to === mixerId && l.inp === index && l.type === 'audio' && !l.disabled);
  if (!link) return null;
  const byId = new Map(graph.nodes.map((n) => [n.id, n]));
  const chain = [], sends = [], seen = new Set();
  let node = byId.get(link.from), into = { to: mixerId, input: link.inName }, straight = true;
  // the input of a bus that a send feeds: the send itself is the source
  while (link.outName !== 'send' && node && !seen.has(node.id)) {
    const isSend = node.tpl === 'send', at = node.id;
    if (!isSend && !isEffect(node)) break;
    seen.add(at);
    const input = isSend ? 0 : audioInput(node), back = graph.links.find((l) => l.to === at && l.inp === input && !l.disabled);
    if (!back) break;   // a block with nothing in front of it is the start of the lane
    if (isSend) {
      if (chain.length) straight = false;
      sends.unshift(node);
      into = { to: at, input: back.inName };
    } else chain.unshift(node);
    node = byId.get(back.from);
  }
  return { link, source: node, chain, sends, into, straight };
}

// the kind of a send: the type of the effect that its bus plays into
function sendKind(graph, send) {
  const bus = graph.nodes.find((n) => n.tpl === 'bus' && graph.links.some((l) => l.to === n.id && l.from === send.id && l.outName === 'send'));
  const out = bus && graph.links.find((l) => l.from === bus.id);
  return out ? graph.nodes.find((n) => n.id === out.to)?.tpl : null;
}

/** The send of a lane to the shared bus of a kind of effect: { send, level } (-60 dB is off), or null when there is none. */
export function sendOf(graph, lane, kind) {
  const send = lane.sends.find((node) => sendKind(graph, node) === kind);
  if (!send) return null;
  const text = channelText(send.params, 'level', 1), level = Number.parseFloat(isChannelCurve(text) ? firstCurveValue(text) : text);
  return { send, level: Number.isFinite(level) ? Math.max(OFF_DB, Math.min(0, level)) : -12, curve: isChannelCurve(text) };
}

/** The blocks whose sound can drive the key of a block (its sidechain): [{ id, output, title }]. */
export const keySources = (graph, block) => graph.nodes.filter((n) => n.id !== block && !n.isGroup && !n.proxy).flatMap((n) => {
  const output = (n.outs ?? []).find(([, type]) => type === 'audio')?.[0];
  return output ? [{ id: n.id, output, title: n.title || n.id }] : [];
});
