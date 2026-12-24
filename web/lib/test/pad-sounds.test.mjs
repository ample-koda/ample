// What the page reads of a sound file for a pad (pad-sounds.mjs); the rules it shares with the Studio are in spec-tests/twins/pad-sounds.json.
import test from 'node:test';
import assert from 'node:assert/strict';
import { wavInfo } from '../pad-sounds.mjs';
import { encodeRecording } from '../recorder-model.mjs';
import { voiceOfNote } from '../live-drums-model.mjs';

const half = new Float32Array(4000);
test('a WAV that the engine reads keeps its bytes: its length and channels', () => {
  assert.deepEqual(wavInfo(encodeRecording(half, null, 8000, '16')), { seconds: 0.5, channels: 1 });
  assert.deepEqual(wavInfo(encodeRecording(half, half, 8000, '24')), { seconds: 0.5, channels: 2 });
  assert.deepEqual(wavInfo(encodeRecording(half, null, 8000, 'float')), { seconds: 0.5, channels: 1 });
});
test('one that the engine does not read is decoded: an extensible header, float of 64 bits, a packed format, no WAV', () => {
  const as = (code, bits) => {
    const bytes = encodeRecording(half, null, 8000, '24'), view = new DataView(bytes.buffer);
    view.setUint16(20, code, true); view.setUint16(34, bits, true);
    return wavInfo(bytes);
  };
  assert.equal(as(0xfffe, 24), null); assert.equal(as(3, 64), null); assert.equal(as(17, 4), null);
  assert.equal(wavInfo(new TextEncoder().encode('ID3 this is an mp3')), null);
  assert.equal(wavInfo(encodeRecording(half, null, 8000, '16').subarray(0, 30)), null);   // cut off in its header
});
test('a note plays the voice of its own sound file, else its General MIDI drum', () => {
  const kit = { params: { map: '"kick:samples/a/b;note-100:samples/a/door"' } };
  assert.deepEqual([voiceOfNote(kit, 100), voiceOfNote(kit, 101), voiceOfNote(kit, 36), voiceOfNote(null, 36)], ['note-100', null, 'kick', 'kick']);
});
