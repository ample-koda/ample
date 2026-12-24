// The five full songs of spec-tests/tracker/songs.json and ways to make their sound (Songs.cs does the same in C#).
import assert from 'node:assert/strict';
import { createHash } from 'node:crypto';
import { TrackerPlayer } from '../tracker/index.mjs';
import { TrackerLimitsK } from '../tracker/model/limits.mjs';
import { trackerPlayOptions } from '../tracker/playing/options.mjs';
import { corpusJson } from './tracker-fixtures.mjs';
import { moduleOfCase, moduleOfText } from './tracker-tracer.mjs';

export const songs = new Map(corpusJson('songs.json').songs.map((one) => [one.name, moduleOfCase(one, one.name)]));
export const songNames = [...songs.keys()];

// A second of tail unless said otherwise.
export const optionsOf = (init = {}) => trackerPlayOptions({ tailSeconds: 1, ...init });
export const planOf = (module, options = optionsOf(), limits = TrackerLimitsK.Default) => TrackerPlayer.prepare(module, options, limits, null);
export const songPlan = (name, init = {}) => planOf(songs.get(name), optionsOf(init));
export const textPlan = (text, init = {}) => planOf(moduleOfText(text, 'a text'), trackerPlayOptions({ tail: 0, ...init }));

// The next frames of a player, made in blocks.
export function nextOf(player, frames, block = 512) {
  const sound = new Float32Array(frames * 2);
  for (let at = 0; at < frames; at += block) {
    const size = Math.min(block, frames - at);
    player.render(sound.subarray(at * 2, (at + size) * 2), null, size);
  }
  return sound;
}

export const wholeOf = (plan, block = 512) => nextOf(new TrackerPlayer(plan), plan.lengthFrames, block);

// The mix first, then the eight lanes.
export function withLanes(player, frames) {
  const all = Array.from({ length: 9 }, () => new Float32Array(frames * 2));
  for (let at = 0; at < frames; at += 512) {
    const size = Math.min(512, frames - at), parts = all.map((one) => one.subarray(at * 2, (at + size) * 2));
    player.render(parts[0], parts.slice(1), size);
  }
  return all;
}

// Fails at the first sample that is further away than allowed, with its frame.
// Near counts for sounds up to 1 and grows with louder ones: at 20 two neighbouring numbers of 32 bits already lie 2e-6 apart.
export function nearSamples(wanted, found, near, where) {
  assert.equal(found.length, wanted.length, where);
  for (let i = 0; i < wanted.length; i++) {
    if (!(Math.abs(wanted[i] - found[i]) <= near * Math.max(1, Math.abs(wanted[i])))) assert.fail(`${where}: frame ${i >> 1}, side ${i & 1} is ${found[i]} and not ${wanted[i]}`);
  }
}

export const sameSound = (wanted, found, where) => nearSamples(wanted, found, 0, where);
export const differs = (a, b) => a.length !== b.length || a.some((x, i) => x !== b[i]);
export const isHeard = (sound) => sound.some((x) => x !== 0);

// The hash of the bits, low byte first, as C# makes it.
export function hashOf(sound) {
  const bytes = Buffer.alloc(sound.length * 4);
  for (let i = 0; i < sound.length; i++) bytes.writeFloatLE(sound[i], i * 4);
  return createHash('sha256').update(bytes).digest('hex');
}

export const failsWith = (code, work) => assert.throws(work, (error) => error.code === code);
export const isStopped = (work) => assert.throws(work, (error) => error.name === 'AbortError');
