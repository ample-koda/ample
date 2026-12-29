// What the sampler twin needs to make a plain sampler block on the clock of a song with later tempos or meters (clock-instruments.mjs): the text of the song and the block's place
// in it, the sections of the template, and the file of the block, read from the project. Null when it cannot be had; the caller then plays the take of the build.
import { getToken } from './api.js';
import { S } from './store.js';

const MOST_BYTES = 32 * 1024 * 1024;

export async function samplerForClock(node, signal) {
  const header = S.doc?.blocks.find((b) => b.name === node.title)?.line, file = String(node.params?.file ?? '').replace(/^"|"$/g, '').trim();
  if (header === undefined || !file || !S.tpl?.sampler?.sections) return null;
  const response = await fetch(`/api/project/audio?path=${encodeURIComponent(file)}`, { headers: { 'X-Ample-Token': getToken() }, signal });
  if (!response.ok || Number(response.headers.get('content-length')) > MOST_BYTES) return null;
  return { lines: String(S.doc.text).split(/\r?\n/), header, block: node.title, specs: S.tpl.sampler.sections, files: { [file]: new Uint8Array(await response.arrayBuffer()) }, seed: 0n };
}
