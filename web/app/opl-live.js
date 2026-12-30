// The live opl block of the browser: one AudioWorklet per audio context (tracker-host/opl-worklet.mjs, the engine of the build) that plays notes the moment they come, with
// the sound of the block. Registered in live-instruments.js, which the keyboard dock, the MIDI input and the piano roll play through. The preview of a build reads the
// block through the same readOplBlock. @ample:opl
import { S } from './store.js';
import { projectBytes } from './tracker-source.js';
import { blockSectionsAsRead } from '../lib/synth-editing.mjs';
import { oplFileNames, oplGain, oplSoundOf } from '../lib/tracker-host/opl-block.mjs';

const loaded = new WeakMap();
const files = new Map();
const MOST_FILES = 16;
document.addEventListener('ample:files-changed', () => files.clear());

async function bytesOf(path, signal) {
  if (files.has(path)) return files.get(path);
  const bytes = await projectBytes(path, signal);
  if (!bytes) throw new Error(`the file ${path} cannot be loaded`);
  files.set(path, bytes);
  while (files.size > MOST_FILES) files.delete(files.keys().next().value);
  return bytes;
}

/** The sound of an opl block of the open song, with the files it names: what OplEngine takes. It throws an Error with a sentence when that cannot be done. */
export async function readOplBlock(node, params = node.params, signal = null) {
  const lines = String(S.doc?.text ?? '').split(/\r?\n/), header = S.doc?.blocks.find((b) => b.name === node.title)?.line;
  const sections = header === undefined ? [] : blockSectionsAsRead(lines, header), specs = S.tpl.opl.sections, read = {};
  for (const name of oplFileNames(params, sections, specs)) read[name] = await bytesOf(name, signal);
  return oplSoundOf(node.title ?? 'opl', params, sections, specs, read);
}

/** The live OPL of an audio context: { node, set(params, defaults, block), noteOn, noteOff, allOff, connect } (a promise). */
export function oplLive(ctx) {
  if (!loaded.has(ctx)) {
    loaded.set(ctx, (async () => {
      await ctx.audioWorklet.addModule(new URL('../lib/tracker-host/opl-worklet.mjs', import.meta.url));
      const node = new AudioWorkletNode(ctx, 'ample-opl', { numberOfInputs: 0, outputChannelCount: [2] });
      const send = (message) => node.port.postMessage(message);
      const wired = new Set();
      let last = '', asked = 0;
      return {
        node,
        set(params, _defaults, block = { title: 'opl', params }) {
          const mine = ++asked, gain = String(params?.enabled ?? 'on') === 'off' ? 0 : oplGain(params ?? {});
          readOplBlock(block, params ?? {}).then((sound) => {
            if (mine !== asked) return;   // a newer setting is on its way
            const text = JSON.stringify([[...sound.bytes], sound.voices, sound.deepTremolo, sound.deepVibrato, sound.cents && [...sound.cents]]);
            send({ type: 'settings', gain, ...(text === last ? {} : { sound }) });
            last = text;
          }).catch((error) => console.warn(`The live OPL keeps its sound: ${error.message}`));
        },
        noteOn(pitch, velocity = 96, at = 0) { send({ type: 'on', pitch, velocity, at }); },
        noteOff(pitch, at = 0) { send({ type: 'off', pitch, at }); },
        allOff() { send({ type: 'all-off' }); },
        connect(destination) { if (!wired.has(destination)) { node.connect(destination); wired.add(destination); } },
      };
    })().catch((error) => { loaded.delete(ctx); throw error; }));
  }
  return loaded.get(ctx);
}
