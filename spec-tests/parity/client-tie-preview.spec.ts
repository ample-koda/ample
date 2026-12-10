import { test, expect } from '@playwright/test';
import fs from 'node:fs';
import path from 'node:path';
import { freshServer, openApp } from '../../web/tests/support';

// The browser previews of a piano and a synth play a note tied over a bar line as the build does (review of #2031): in an ample 1 song a piano without
// `ties` strikes every piece again and a synth strikes an off-grid piece again; `ties join` holds the note. The renders run in the page through the app's
// own modules (the sample-set piano of the preview, the synth worker) with the graph nodes as the app has them (raw, as the roll preview passes them).
const song = `composition "Tie preview" { ample 1  tempo 120  master-seed 3 }

midi-clip c at 1 for 3 {
  notes "1:0.0133:3.9867:60:100;tie=1 2:0:2:60:100;tie=1"
}

piano keys {
  set samples/keys
  humanize 0
  from c.notes -> notes
}

piano held {
  set samples/keys
  humanize 0
  ties join
  from c.notes -> notes
}

synth lead {
  wave saw
  from c.notes -> notes
}

synth leadjoin {
  wave saw
  ties join
  from c.notes -> notes
}

mixer mix {
  from keys.audio -> audio1
  from held.audio -> audio2
  from lead.audio -> audio3
  from leadjoin.audio -> audio4
}

master master {
  from mix.audio -> audio
}
`;

function toneWav() {
  const frames = 44100 * 4, data = Buffer.alloc(frames * 2), wav = Buffer.alloc(44 + data.length);
  wav.write('RIFF', 0); wav.writeUInt32LE(wav.length - 8, 4); wav.write('WAVE', 8); wav.write('fmt ', 12);
  wav.writeUInt32LE(16, 16); wav.writeUInt16LE(1, 20); wav.writeUInt16LE(1, 22); wav.writeUInt32LE(44100, 24);
  wav.writeUInt32LE(88200, 28); wav.writeUInt16LE(2, 32); wav.writeUInt16LE(16, 34); wav.write('data', 36); wav.writeUInt32LE(data.length, 40);
  for (let i = 0; i < frames; i++) data.writeInt16LE(Math.round(Math.sin(i * 2 * Math.PI * 261.63 / 44100) * 9000 * Math.exp(-i / 60000)), i * 2);
  data.copy(wav, 44);
  return wav;
}

freshServer({ song, prepare: (_cli, folder) => {
  const directory = path.join(folder, 'samples', 'keys');
  fs.mkdirSync(directory, { recursive: true });
  fs.writeFileSync(path.join(directory, 'c4.wav'), toneWav());
} });

test('an ample 1 piano and synth strike a tied piece again in the browser preview, ties join holds it @quarantine', async ({ page }) => {
  await openApp(page, { reset: false });
  await expect.poll(() => page.evaluate(() => (window as any).AMPLE_STATE.doc.diagnostics.filter((d: any) => d.severity === 'error').length)).toBe(0);
  const result = await page.evaluate(async () => {
    const store = await import('/app/store.js');
    const preview = await import('/app/clientside-preview.js');
    const synth = await import('/lib/clientside-synth.mjs');
    const steps = await import('/lib/ample-steps.mjs');
    const nodes = store.flat().nodes, node = (title: string) => nodes.find((n: any) => n.title === title);
    const pieces = [
      { bar: 1, beat: 0.0133, beats: 3.9867, pitch: 60, velocity: 100, tie: true },
      { bar: 2, beat: 0, beats: 2, pitch: 60, velocity: 100, tie: true },
    ];
    const plain = pieces.map(({ tie, ...rest }) => rest);
    const ctx = new OfflineAudioContext(1, 1, 44100);
    const piano = async (title: string, notes: any[]) =>
      Array.from((await preview.previewPitchedSampleSet({ ...node(title), parts: [] }, ctx, new AbortController().signal, { firstBar: 1, bars: 3 }, 3, async () => notes)).channels[0] as Float32Array);
    const lead = async (title: string, notes: any[]) =>
      Array.from((await synth.renderSynthChannels(notes, steps.playedParams(node(title), {}, 1), 44100, 1, 3, 88200, new AbortController().signal))[0] as Float32Array);
    const same = (a: number[], b: number[]) => a.length === b.length && a.every((v, i) => v === b[i]);
    return {
      pianoStrikes: same(await piano('keys', pieces), await piano('keys', plain)),
      pianoHolds: !same(await piano('held', pieces), await piano('held', plain)),
      pianoDiffers: !same(await piano('keys', pieces), await piano('held', pieces)),
      synthStrikes: same(await lead('lead', pieces), await lead('lead', plain)),
      synthHolds: !same(await lead('leadjoin', pieces), await lead('leadjoin', plain)),
    };
  });
  expect(result).toEqual({ pianoStrikes: true, pianoHolds: true, pianoDiffers: true, synthStrikes: true, synthHolds: true });
});
