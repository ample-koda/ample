// Which values of a block a reset leaves alone: those that automation or a control moves. Twin of SongDocument.WhyNoReset in the Studio.
import { channelOf, channelSteered, channelText } from './mix-channels.mjs';

// a call of a curve, alone or as an item of a list (gains, pan and levels of a mixer); with spaces before its bracket too (curve-calls.mjs)
const CURVE = /(^|[\s"])(auto|lfo|env|fadein|fadeout)[ \t]*\(/;

/** Why a reset of a parameter writes nothing: 'automation', 'a control' or ''. params: the written ones, with those of the sections for a dotted name. */
export function keptWhy(node, links, name, params = node?.params) {
  if (!node) return '';
  const channel = channelOf(name);
  const written = channel ? channelText(params, channel.kind, channel.input) : params?.[name];
  if (CURVE.test(String(written ?? ''))) return 'automation';
  return channelSteered(params, links, node.id, name) ? 'a control' : '';
}

/** The defaults that a reset of a whole block writes, and the ones it keeps with the reason. why: (name) => the reason or ''. */
export function resetChoice(defaults, why) {
  const reset = [], kept = [];
  for (const item of defaults) {
    const reason = why(item.name);
    if (reason) kept.push({ name: item.name, why: reason });
    else reset.push(item);
  }
  return { reset, kept };
}
