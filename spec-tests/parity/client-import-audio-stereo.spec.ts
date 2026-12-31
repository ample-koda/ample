import { test, expect } from '@playwright/test';
import fs from 'node:fs';
import path from 'node:path';
import { freshServer, openApp } from '../../web/tests/support';

// A stereo file keeps both channels in the browser as in the build (file-read, ample 4): the same rule in the preview (the decoder of the browser) and on the clock of the song (sound-file.mjs).
const block = (name: string, file: string, line = '') => `import-audio ${name} at 1 for 1 {\n  file ${file}\n${line}}\n\n`;
const song = `composition "Stereo files" { ample 4  tempo 120  master-seed 17 }\n\n`
  + block('high', 'high.wav') + block('deep', 'deep.wav') + block('looped', 'deep.wav', '  loop on\n') + block('six', 'six.wav')
  + block('kept', 'high.wav', '  file-read ample-legacy-v0.3.2\n')
  + `ambience room at 1 for 1 {\n  file high.wav\n  segment 0.3 s\n  crossfade 0.1 s\n}\n\n`
  + `ambience hall at 1 for 1 {\n  file high.wav\n  segment 0.3 s\n  crossfade 0.1 s\n  file-read ample-legacy-v0.3.2\n}\n\n`
  + `mixer mix {\n  from high.audio -> audio1\n  from deep.audio -> audio2\n`
  + `  from looped.audio -> audio3\n  from kept.audio -> audio4\n  from room.audio -> audio5\n  from hall.audio -> audio6\n}\n\nmaster master {\n  from mix.audio -> audio\n}\n`;

// 32-bit floats: a tone in the first channel, silence in the others
function wavOf(rate: number, channels: number) {
  const frames = rate / 2, data = Buffer.alloc(frames * channels * 4), head = Buffer.alloc(44);
  head.write('RIFF', 0); head.writeUInt32LE(36 + data.length, 4); head.write('WAVEfmt ', 8); head.writeUInt32LE(16, 16); head.writeUInt16LE(3, 20); head.writeUInt16LE(channels, 22);
  head.writeUInt32LE(rate, 24); head.writeUInt32LE(rate * channels * 4, 28); head.writeUInt16LE(channels * 4, 32); head.writeUInt16LE(32, 34); head.write('data', 36);
  head.writeUInt32LE(data.length, 40);
  for (let i = 0; i < frames; i++) data.writeFloatLE(Math.sin(2 * Math.PI * 440 * i / rate) * 0.5, i * channels * 4);
  return Buffer.concat([head, data]);
}

freshServer({
  song,
  prepare: (_cli, folder) => {
    for (const [name, rate, channels] of [['high', 48000, 2], ['deep', 44100, 2], ['six', 48000, 6]] as const) fs.writeFileSync(path.join(folder, `${name}.wav`), wavOf(rate, channels));
  },
});

test('a stereo file stays stereo in the browser at every rate, and the word of ample 3 keeps it mono', async ({ page }) => {
  await openApp(page, { reset: false });
  const heard = await page.evaluate(async () => {
    const [preview, store] = await Promise.all([import('/app/clientside-preview.js' as string), import('/app/store.js' as string)]);
    const signal = new AbortController().signal, context = new AudioContext(), peaks: Record<string, unknown> = {};
    const peakOf = (channels: Float32Array[]) => channels.map((c) => Math.round(c.reduce((most, v) => Math.max(most, Math.abs(v)), 0) * 100) / 100);
    for (const node of store.flat().nodes.filter((n: { tpl: string }) => n.tpl === 'import-audio')) {
      try { peaks[node.id] = peakOf((await preview.projectFileAudio(node, context, signal)).channels); } catch (error) { peaks[node.id] = String((error as Error).message); }
      const exact = await preview.projectFileOnClock(node, signal, 44100);
      peaks[`${node.id} exact`] = exact && peakOf(exact.channels);
    }
    for (const node of store.flat().nodes.filter((n: { tpl: string }) => n.tpl === 'ambience')) {
      const { channels } = await preview.previewAmbience(node, context, signal, null, 1), exact = await preview.projectFileOnClock(node, signal, 44100);
      peaks[node.id] = [channels.length, ...channels.map((c: Float32Array) => c.some((v) => Math.abs(v) > 0.1))];
      peaks[`${node.id} exact`] = peakOf(exact.channels);
    }
    return peaks;
  });
  expect(heard).toEqual({
    high: [0.5, 0], 'high exact': [0.5, 0], deep: [0.5, 0], 'deep exact': [0.5, 0], looped: [0.5, 0], 'looped exact': [0.5, 0],
    six: expect.stringContaining('6 channels'), 'six exact': null, kept: [0.25], 'kept exact': [0.25],
    room: [2, true, false], 'room exact': [0.5, 0], hall: [1, true], 'hall exact': [0.25],
  });
});
