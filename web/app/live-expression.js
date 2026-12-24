// The one wheel and vibrato of the page (web/lib/live-expression.mjs) on the shared audio context: the keyboard dock, the Jam and the own sound follow it. @ample:virtual-keyboard
import { createLiveExpression } from '../lib/live-expression.mjs';
import { liveAudioContext } from './live-play.js';

const made = new WeakMap();
/** The expression of an audio context, made at the first use. */
export function liveExpression(ctx = liveAudioContext()) {
  if (!made.has(ctx)) made.set(ctx, createLiveExpression(ctx));
  return made.get(ctx);
}
/** Lets the instrument of an AudioWorklet follow (its `detune` parameter comes from bend-source.mjs). */
export const followWorklet = (ctx, node) => liveExpression(ctx).follow(node.parameters?.get('detune'));
