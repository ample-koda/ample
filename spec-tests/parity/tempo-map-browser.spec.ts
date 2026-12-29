import { expect, Page, test } from '@playwright/test';
import fs from 'node:fs';
import path from 'node:path';
import { fileURLToPath } from 'node:url';
import { freshServer, openApp } from '../../web/tests/support';
import { TEMPO_MAP_CASES, busSong, clickSong, delaySong, duckSong, fadeSong, filterSong, sequencerSong, tempoMapSong, trackerSong, tremoloSong } from '../../web/lib/tempo-map-references.mjs';

// Songs with later tempo and meter entries in the browser (plan/tracker/LIVE-TEMPO.md, section 5): the live chain plays a synth and a bass on the clock of the song,
// the preview makes the mixer and the master on it, and every sound is held against the take of the build. Where the path is exact the samples are equal.
const ALL = 'tempo 180 at 2 over 1  meter 7/8 at 3  tempo 100 at 4';   // a tempo change, a ramp and a 7/8 bar
// a volume block after the mixer: the live chain is built from an effect, the master is what the preview makes
const withVolume = (text: string) => {
  const made = text.replace(/master master \{\n((?: {2}tail off\n)?) {2}from (\w+)\.audio -> audio/, 'volume vol {\n  from $2.audio -> audio\n}\n\nmaster master {\n$1  from vol.audio -> audio');
  if (made === text) throw new Error('the master of this song has another form, so it got no volume block:\n' + text);   // else every test below fails far from its cause
  return made;
};
const song = (head: string, at: number, bars: number) => withVolume(tempoMapSong('synth', head, at, bars, undefined, { also: 'bass', mixed: true }));
const plain = (head: string, at: number, bars: number) => tempoMapSong('synth', head, at, bars, undefined, { also: 'bass', mixed: true });
// a click and a sequencer in a song of their own, with a volume block after them for the live chain
const afterVolume = withVolume, afterEffect = withVolume;
const floats = (text: string) => text.replace('takes 16  ', '');   // what a song has by default: float takes
const TRACKER_SONGS: Record<string, string> = {
  'tracker in a mixer with a synth': floats(TEMPO_MAP_CASES['master-tracker-mixer~all'].song), 'tracker, takes 16': TEMPO_MAP_CASES['master-tracker-mixer~all'].song,
  'tracker by itself, from bar 3': floats(TEMPO_MAP_CASES['master-tracker~middle'].song), 'tracker with the notes of a clip': floats(TEMPO_MAP_CASES['master-tracker-notes~all'].song),
  'tracker that begins again at every placement': floats(TEMPO_MAP_CASES['master-tracker-restart~all'].song), 'lane of a tracker': floats(TEMPO_MAP_CASES['master-tracker-lane~all'].song),
  'tracker behind a delay': floats(TEMPO_MAP_CASES['tracker-delay~all'].song), 'synth and bass in floats': floats(plain(ALL, 1, 4)),
  // no placement: the song is as long as the module, two bars, while the clip has one
  'tracker without a placement': floats(trackerSong(ALL, 1, 1, { place: '', lines: '  tempo song\n' })),
};
const SONGS: Record<string, string> = {
  importMiddle: afterVolume(TEMPO_MAP_CASES['import-audio~middle-crop-offset'].song),
  ambienceMiddle: afterVolume(TEMPO_MAP_CASES['ambience~middle-short'].song), physicalMaster: TEMPO_MAP_CASES['physical2~all-bowed'].song,
  macroMaster: TEMPO_MAP_CASES['macro2~all-string'].song, importAudio: afterVolume(TEMPO_MAP_CASES['import-audio~all-crop-offset'].song),
  importLoop: afterVolume(TEMPO_MAP_CASES['import-audio~all-loop'].song), ambience: afterVolume(TEMPO_MAP_CASES['ambience~all-short'].song),
  importMaster: TEMPO_MAP_CASES['import-audio~all-crop-offset'].song, ambienceMaster: TEMPO_MAP_CASES['ambience~all-short'].song,
  sampler2: afterVolume(TEMPO_MAP_CASES['sampler2~all-filter'].song), sampler2Master: TEMPO_MAP_CASES['sampler2~all-filter'].song,
  filter: afterEffect(filterSong(ALL, 1, 4)), filterMiddle: afterEffect(filterSong(ALL, 3, 2)), filterMaster: filterSong(ALL, 1, 4),
  delay: afterEffect(delaySong(ALL, 1, 4)), delayMiddle: afterEffect(delaySong(ALL, 3, 2)), delayMaster: delaySong(ALL, 1, 4),
  duck: afterEffect(duckSong(ALL, 1, 4)), duckMiddle: afterEffect(duckSong(ALL, 3, 2)), duckMaster: duckSong(ALL, 1, 4),
  fade: afterEffect(fadeSong(ALL, 1, 4)), fadeMiddle: afterEffect(fadeSong(ALL, 3, 2)), fadeMaster: fadeSong(ALL, 1, 4),
  tremolo: afterEffect(tremoloSong(ALL, 1, 4)), tremoloMiddle: afterEffect(tremoloSong(ALL, 3, 2)), click: afterVolume(clickSong(ALL, 1, 4)),
  sequencer: afterVolume(sequencerSong(ALL, 1, 4)), clickMaster: clickSong(ALL, 1, 4), sequencerMaster: sequencerSong(ALL, 1, 4),
  sampler: afterVolume(tempoMapSong('sampler', ALL, 1, 4)), samplerMaster: tempoMapSong('sampler', ALL, 1, 4),
  oplMaster: tempoMapSong('opl', ALL, 1, 4), tremoloMaster: tremoloSong(ALL, 1, 4), busMaster: busSong(ALL, 1, 4), all: song(ALL, 1, 4),
  middle: song(ALL, 3, 2), one: song('', 1, 3), previewAll: plain(ALL, 1, 4), previewOne: plain('', 1, 3),
};
// the sampler plays a short CC0 note of the repository, copied into the project (as the conformance songs do)
freshServer({ song: SONGS.all, prepare: (_cli, folder) => {
  fs.cpSync(path.resolve(path.dirname(fileURLToPath(import.meta.url)), '../tracker-block/fixtures'), path.join(folder, 'trackers'), { recursive: true });
  fs.mkdirSync(path.join(folder, 'recordings'), { recursive: true });
  fs.copyFileSync(path.resolve(path.dirname(fileURLToPath(import.meta.url)), '../../docs-site/example-assets/files/guitar/c4.wav'), path.join(folder, 'recordings', 'guitar-c4.wav'));
  fs.copyFileSync(path.resolve(path.dirname(fileURLToPath(import.meta.url)), '../../docs-site/example-assets/files/minuet-synth.wav'), path.join(folder, 'recordings', 'minuet.wav'));
} });

/** In the page: the take of a block of the last build as floats, and the distance of a sound to it. */
const HELPERS = `
  const store = await import('/app/store.js'), api = await import('/app/api.js');
  const wavOf = (buffer) => {
    const view = new DataView(buffer); let at = 12, channels = 0, bits = 0, float = false, rate = 0;
    while (at + 8 <= view.byteLength) {
      const id = String.fromCharCode(...new Uint8Array(buffer, at, 4)), size = view.getUint32(at + 4, true), data = at + 8;
      if (id === 'fmt ') { float = view.getUint16(data, true) === 3; channels = view.getUint16(data + 2, true); rate = view.getUint32(data + 4, true); bits = view.getUint16(data + 14, true); }
      if (id === 'data') {
        const step = bits / 8, frames = Math.floor(size / step / channels), out = Array.from({ length: channels }, () => new Float32Array(frames));
        for (let f = 0; f < frames; f++) for (let c = 0; c < channels; c++) {
          const p = data + (f * channels + c) * step;
          out[c][f] = float ? view.getFloat32(p, true) : view.getInt16(p, true) / 32768;
        }
        return { sampleRate: rate, float, channels: out };
      }
      at += 8 + size + (size & 1);
    }
    throw new Error('no data in the wav');
  };
  const take = async (block) => {
    if (!store.S.build.takes[block]) await store.build();
    const id = store.S.build.takes[block];
    if (!id) throw new Error('no take for ' + block + ': ' + Object.keys(store.S.build.takes));
    const got = await fetch('/api/takes/' + encodeURIComponent(id) + '/download?format=wav', { headers: { 'X-Ample-Token': api.getToken() } });
    if (!got.ok) throw new Error(got.status + ' for ' + block);
    return wavOf(await got.arrayBuffer());
  };
  /** How far a sound is from a take: frames of both, the first frame that differs, the worst difference and the distance in dB below the take. */
  const distance = (made, built, offset = 0, bits16 = false) => {
    // a take of the build is 16 bits: a sound made in floats is rounded to its 16 bits as the playback and the build's last step do (half away from zero)
    const same = bits16 ? (v) => Math.sign(v) * Math.floor(Math.abs(v) * 32768 + 0.5) / 32768 : (v) => v;
    const frames = Math.min(made.channels[0].length - offset, built.channels[0].length); let rest = 0;
    for (let c = 0; c < built.channels.length; c++) for (let f = frames; f < built.channels[c].length; f++) rest = Math.max(rest, Math.abs(built.channels[c][f]));
    let first = -1, worst = 0, diff = 0, energy = 0, differing = 0;
    for (let f = 0; f < frames; f++) for (let c = 0; c < built.channels.length; c++) {
      const a = same(made.channels[Math.min(c, made.channels.length - 1)][offset + f]), b = built.channels[c][f], d = a - b;
      if (d !== 0) { differing++; if (first < 0) first = f; }
      worst = Math.max(worst, Math.abs(d)); diff += d * d; energy += b * b;
    }
    const db = energy ? Math.round(10 * Math.log10(Math.max(diff, 1e-30) / energy) * 10) / 10 : null;
    return { made: made.channels[0].length, built: built.channels[0].length, compared: frames, restOfTake: rest, first, differing, worst, db };
  };
`;

/** Puts a song in the project, reloads the app on it and waits for its parse. */
async function put(page: Page, text: string) {
  const { api } = await import('../../web/tests/support');
  // the page of a test before may still save its own text: the song is put again until the app shows it
  for (let tries = 0; tries < 4; tries++) {
    const { version } = await api('/api/doc?path=song.amplet');
    const answer = await api('/api/doc', { method: 'PUT', body: { path: 'song.amplet', text, baseVersion: version } });
    expect(answer.version).toBeTruthy();
    await page.goto(page.url().split('?')[0]);
    await page.waitForSelector('body[data-ready="1"]');
    if (await page.evaluate(() => (window as any).AMPLE_STATE?.doc?.text).then((t) => t === text)) break;
    await page.waitForTimeout(500);
  }
  await expect.poll(() => page.evaluate(() => (window as any).AMPLE_STATE?.doc?.text)).toBe(text);
  await expect.poll(() => page.evaluate(() => (window as any).AMPLE_STATE.doc.diagnostics.filter((d: any) => d.severity === 'error').length)).toBe(0);
}

/** The live chain: what the synth and the bass of the chain of the master are in the chain, and the sound of each against its take. */
const live = (page: Page, blocks: string[]) => page.evaluate(async ({ helpers, blocks }) => {
  const AsyncFunction = Object.getPrototypeOf(async () => {}).constructor;
  return new AsyncFunction('blocks', `${helpers}
    const { planChain } = await import('/lib/live-chain-model.mjs'), { renderLocal } = await import('/app/live-local.js'), { songChanges } = await import('/app/song-time.js');
    const flat = store.flat(), plan = planChain({ nodes: flat.nodes, links: flat.links, target: 'vol', takeOf: () => 'unbuilt', songVersion: 4, mapped: songChanges() });
    const out = {}, made = new Map();
    for (const id of blocks) {
      const item = plan.items.find((i) => i.id === id || i.base === id);
      if (!item) { out[id] = { plan: plan.items.map((i) => i.id + ':' + i.kind + ':' + i.tpl) }; continue; }
      const node = flat.nodes.find((n) => n.id === id);
      const { songPlaces } = await import('/app/song-time.js'), offset = Math.round(songPlaces().secondsAt(node.parts?.length ? Math.min(...node.parts.map((p) => p.at)) : 1) * 44100);
      const paramsOf = (n) => flat.nodes.find((x) => x.id === String(n).split(':')[0]).params;
      const audio = await renderLocal(item, { paramsOf, inputs: made, context: new AudioContext(), signal: new AbortController().signal });
      made.set(item.id, audio);
      out[id] = { kind: item.kind, onClock: Boolean(item.onClock), changes: songChanges(), offset, ...distance(audio, await take(id), offset) };
    }
    return out;`)(blocks);
}, { helpers: HELPERS, blocks });

/** The preview of the master (or the mixer): the last client mix as a float file against the take of the same block. */
const preview = (page: Page, target: string) => page.evaluate(async ({ helpers, target }) => {
  const AsyncFunction = Object.getPrototypeOf(async () => {}).constructor;
  return new AsyncFunction('target', `${helpers}
    const preview = await import('/app/clientside-preview.js');
    await store.build();
    store.S.range = null;
    await preview.buildAndPlayClientPreview();
    const blob = preview.exportClientMix({ depth: 32, limiter: false, dither: false });
    if (!blob) throw new Error('no client mix');
    const made = wavOf(await blob.arrayBuffer());
    document.querySelector('#btn-stop')?.click();
    return { toast: document.querySelector('#toast')?.textContent || '', ...await take(target).then((built) => distance(made, built, 0, !built.float)) };`)(target);
}, { helpers: HELPERS, target });

test('@audio the live chain plays the synth and the bass of a song with a tempo change, a ramp and a 7/8 bar as the build', async ({ page }) => {
  test.setTimeout(180_000);
  await openApp(page, { reset: false });
  await put(page, SONGS.all);
  const made = await live(page, ['fx', 'gx']);
  console.log('live all', JSON.stringify(made));
  for (const id of ['fx', 'gx']) {
    expect(made[id].kind, id).toBe('local');
    expect(made[id].onClock, id).toBe(true);
    expect(made[id].differing, JSON.stringify(made[id])).toBe(0);
  }
});

test('@audio the live chain plays a block that begins in the middle of such a song as the build', async ({ page }) => {
  test.setTimeout(180_000);
  await openApp(page, { reset: false });
  await put(page, SONGS.middle);
  const made = await live(page, ['fx', 'gx']);
  console.log('live middle', JSON.stringify(made));
  for (const id of ['fx', 'gx']) { expect(made[id].onClock, id).toBe(true); expect(made[id].differing, JSON.stringify(made[id])).toBe(0); }
});

for (const name of ['click', 'sequencer', 'sampler', 'sampler2', 'importAudio', 'importLoop', 'ambience', 'importMiddle', 'ambienceMiddle']) {
  test(`@audio the live chain plays a ${name} of such a song as the build`, async ({ page }) => {
    test.setTimeout(180_000);
    await openApp(page, { reset: false });
    await put(page, SONGS[name]);
    const made = await live(page, ['fx']);
    console.log(`live ${name}`, JSON.stringify(made));
    expect(made.fx.kind).toBe('local');
    expect(made.fx.onClock).toBe(true);
    expect(made.fx.differing, JSON.stringify(made.fx)).toBe(0);
  });
}

for (const name of ['tremolo', 'tremoloMiddle', 'fade', 'fadeMiddle', 'duck', 'duckMiddle', 'delay', 'delayMiddle', 'filter', 'filterMiddle']) {
  test(`@audio the live chain plays a synced tremolo or a fade block (${name}) on the clock as the build`, async ({ page }) => {
    test.setTimeout(180_000);
    await openApp(page, { reset: false });
    await put(page, SONGS[name]);
    const made = await live(page, ['fx', 'ef']);
    console.log(`live ${name}`, JSON.stringify(made));
    expect(made.ef.kind).toBe('local');
    expect(made.ef.onClock).toBe(true);
    expect(made.ef.differing, JSON.stringify(made.ef)).toBe(0);
  });
}

test('@audio the loop of the live chain is as long as the song with its tempo changes', async ({ page }) => {
  test.setTimeout(120_000);
  await openApp(page, { reset: false });
  await put(page, SONGS.all);
  const got = await page.evaluate(async () => {
    const chain = await import('/app/live-chain.js'), times = await import('/app/song-time.js');
    const started = await chain.startChain('vol');
    await new Promise((r) => setTimeout(r, 7000));
    const state = chain.chainState(), seconds = times.songPlaces().secondsAt(5);
    const result = { started, loop: state.loop, seconds, window: state.window, position: state.position };
    await chain.stopChain?.();
    return result;
  });
  console.log('loop', JSON.stringify(got));
  expect(got.started).toBe(true);
  expect(got.window.songBars).toBe(4);
  expect(Math.abs(got.loop - got.seconds)).toBeLessThan(0.01);
  expect(got.position).toBeLessThan(got.loop - 0.5);   // 7 s into a loop of 5.4 s: the position has gone round
});

test('@audio the preview of the master through the mixer of such a song is the build, sample for sample', async ({ page }) => {
  test.setTimeout(180_000);
  await openApp(page, { reset: false });
  await put(page, SONGS.previewAll);
  const got = await preview(page, 'master');
  console.log('preview master', JSON.stringify(got));
  expect(got.toast).toContain('Local exact instruments: master');
  expect(got.compared).toBe(got.made);
  expect(got.differing, JSON.stringify(got)).toBe(0);
});

const BEHIND: [string, string][] = [
  ['click', 'clickMaster'], ['sequencer', 'sequencerMaster'], ['opl', 'oplMaster'], ['sampler', 'samplerMaster'],
  ['synced tremolo', 'tremoloMaster'], ['bus', 'busMaster'], ['fade block', 'fadeMaster'], ['duck', 'duckMaster'], ['delay', 'delayMaster'],
  ['filter wobble', 'filterMaster'], ['sampler 2.0 (amp, filter)', 'sampler2Master'], ['import-audio (crop, offset)', 'importMaster'],
  ['ambience', 'ambienceMaster'], ['macro (string engine)', 'macroMaster'], ['physical (bowed)', 'physicalMaster'],
];
for (const [name, song] of BEHIND) {
  test(`@audio the preview of the master behind a ${name} of such a song is the build, sample for sample`, async ({ page }) => {
    test.setTimeout(180_000);
    await openApp(page, { reset: false });
    await put(page, SONGS[song]);
    const got = await preview(page, 'master');
    console.log(`preview ${name}`, JSON.stringify(got));
    expect(got.toast).toContain('Local exact instruments: master');
    expect(got.compared).toBe(got.made);
    expect(got.differing, JSON.stringify(got)).toBe(0);
  });
}

for (const [name, song] of Object.entries(TRACKER_SONGS)) {
  test(`@audio the preview of the master behind a ${name} of such a song is the build, sample for sample`, async ({ page }) => {
    test.setTimeout(180_000);
    await openApp(page, { reset: false });
    await put(page, song);
    const got = await preview(page, 'master');
    console.log(`preview ${name}`, JSON.stringify(got));
    expect(got.toast).toContain('Local exact instruments: master');
    expect([got.compared, got.restOfTake]).toEqual([got.made, 0]);   // the take of the block goes on in silence, the song ends where its tail does
    expect(got.differing, JSON.stringify(got)).toBe(0);
  });
}

test('@audio a tracker whose notes another block changes is taken from the build in such a song', async ({ page }) => {
  test.setTimeout(180_000);
  await openApp(page, { reset: false });
  await put(page, TRACKER_SONGS['tracker with the notes of a clip'].replace('from m.notes -> notes\n  tempo song', 'from up.notes -> notes\n  tempo song')
    .replace('tracker fx', 'transpose up {\n  from m.notes -> notes\n  semitones 12\n}\n\ntracker fx'));
  const got = await preview(page, 'master');
  expect(got.toast).toContain('unsupported audio came from server blocks: master');
  expect(got.toast).not.toContain('Local exact instruments: master');
});

test('@audio a song of one tempo is made by the old paths and plays as before', async ({ page }) => {
  test.setTimeout(180_000);
  await openApp(page, { reset: false });
  await put(page, SONGS.one);
  const old = await (async () => { await put(page, SONGS.previewOne); return preview(page, 'master'); })();
  await put(page, SONGS.one);
  const chain = await live(page, ['fx', 'gx']);
  const mix = old;
  console.log('one tempo', JSON.stringify({ chain, mix }));
  for (const id of ['fx', 'gx']) expect(chain[id].onClock, id).toBe(false);
  expect(mix.toast).not.toContain('Local exact instruments: master');
  expect(mix.db).toBeLessThan(-60);   // the old path of the preview: the instruments are close to the build, as they were before
});
