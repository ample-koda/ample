// A SoundFont 2 file as the engine reads it, in the browser: the RIFF headers (Sf2Reader.cs), the zones of a preset resolved into playable regions with
// their generators and modulators (Sf2Program.Resolve, Sf2Modulators.Merge and the links), and the frames of a sample with the low byte of sm24 below them
// (Sf2Bank.ReadSampleFrames). The twin of the server's SoundFont player (sf2-twin-voice.mjs) reads what this gives, so it plays what the build plays. The
// browser gets a subset of the font with only the presets a song uses (GET /api/soundfont/subset); an SF3 font (Ogg Vorbis samples) is not read here.
// No imports. @ample:sf2-twin

const fail = (text) => { throw new Error(`AMP5311: ${text}`); };
const LITTLE_ENDIAN = new Uint8Array(new Uint16Array([1]).buffer)[0] === 1;
const ascii = (b, at) => String.fromCharCode(b[at], b[at + 1], b[at + 2], b[at + 3]);

/** The defaults of the modulators (Sf2Modulators.Defaults): { source, destination, amount, amountSource, transform, linkTarget }. */
export const DEFAULT_MODS = [
  [0x0502, 48, 960, 0, 0], [0x000D, 6, 50, 0, 0], [0x0081, 6, 50, 0, 0], [0x0587, 48, 960, 0, 0], [0x058B, 48, 960, 0, 0],
  [0x00DB, 16, 200, 0, 0], [0x00DD, 15, 200, 0, 0], [0x028A, 17, 500, 0, 0], [0x020E, 59, 12700, 0x0010, 0],
].map(([source, destination, amount, amountSource, transform]) => ({ source, destination, amount, amountSource, transform, linkTarget: -1 }));

const INSTRUMENT_ONLY = new Set([0, 1, 2, 3, 4, 12, 45, 46, 47, 50, 54, 57, 58, 41, 53, 43, 44]);
const defaultGen = (oper) => (oper === 8 ? 13500
  : [21, 23, 25, 26, 27, 28, 30, 33, 34, 35, 36, 38].includes(oper) ? -12000
    : oper === 46 || oper === 47 || oper === 58 ? -1 : oper === 56 ? 100 : 0);

/** Reads the headers of an .sf2 file (a Uint8Array). Returns { presets, instruments, samples, smpl (Int16 frames), sm24 (bytes or null), extraBits }. */
export function readSf2(bytes) {
  const b = bytes instanceof Uint8Array ? bytes : new Uint8Array(bytes), view = new DataView(b.buffer, b.byteOffset, b.byteLength);
  if (b.length < 12 || ascii(b, 0) !== 'RIFF' || ascii(b, 8) !== 'sfbk') fail('not a SoundFont');
  const riffEnd = 8 + view.getUint32(4, true);
  if (riffEnd < 12 || riffEnd > b.length) fail('RIFF size is truncated or invalid');
  let smplOff = 0, smplLen = 0, sm24Off = 0, sm24Len = 0;
  const pdta = {};
  for (let pos = 12; pos + 8 <= riffEnd;) {
    const size = view.getUint32(pos + 4, true), body = pos + 8;
    if (body + size > riffEnd) fail('chunk runs past the end of the file');
    if (ascii(b, pos) === 'LIST' && size >= 4) {
      const kind = ascii(b, body), innerEnd = body + size;
      for (let inner = body + 4; inner + 8 <= innerEnd;) {
        const csize = view.getUint32(inner + 4, true), cbody = inner + 8, id = ascii(b, inner);
        if (cbody + csize > innerEnd) fail('sub-chunk runs past its list');
        if (kind === 'sdta' && id === 'smpl') { smplOff = cbody; smplLen = csize; }
        else if (kind === 'sdta' && id === 'sm24') { sm24Off = cbody; sm24Len = csize; }
        else if (kind === 'pdta') pdta[id] = b.subarray(cbody, cbody + csize);
        inner = cbody + csize + (csize & 1);
      }
    }
    pos = body + size + (size & 1);
  }
  for (const need of ['phdr', 'pbag', 'pgen', 'inst', 'ibag', 'igen', 'shdr']) if (!pdta[need]) fail('missing pdta chunk');
  const has24 = sm24Len > 0 && sm24Len >= Math.floor(smplLen / 2) && sm24Len <= Math.floor(smplLen / 2) + 1;
  const frames = Math.floor(smplLen / 2), aligned = (b.byteOffset + smplOff) % 2 === 0 && LITTLE_ENDIAN;
  // the frames are read where they lie (no copy of a big font) when the bytes allow it, else copied
  const smpl = aligned ? new Int16Array(b.buffer, b.byteOffset + smplOff, frames) : new Int16Array(frames);
  if (!aligned) for (let i = 0; i < frames; i++) smpl[i] = view.getInt16(smplOff + 2 * i, true);
  const font = {
    presets: [], instruments: [], samples: [], smpl, sm24: has24 ? b.slice(sm24Off, sm24Off + sm24Len) : null,
    extraBits: has24 ? 8 : 0, frames: new Map(), smoothed: new Map(),
  };
  const dv = (chunk) => new DataView(chunk.buffer, chunk.byteOffset, chunk.byteLength);
  const records = (chunk, size) => {
    if (chunk.length % size !== 0 || chunk.length < size) fail('bad record table size');
    return chunk.length / size;
  };
  const zonesOf = (bagChunk, genChunk, modChunk) => {
    const bags = records(bagChunk, 4), bv = dv(bagChunk), gv = dv(genChunk), genCount = records(genChunk, 4);
    const modTotal = modChunk ? Math.floor(modChunk.length / 10) : 0, mv = modChunk ? dv(modChunk) : null;
    const gen = (i) => ({ oper: gv.getUint16(4 * i, true), amount: gv.getInt16(4 * i + 2, true), raw: gv.getUint16(4 * i + 2, true) });
    const mod = (i) => ({
      source: mv.getUint16(10 * i, true), destination: mv.getUint16(10 * i + 2, true), amount: mv.getInt16(10 * i + 4, true),
      amountSource: mv.getUint16(10 * i + 6, true), transform: mv.getUint16(10 * i + 8, true), linkTarget: -1,
    });
    const genStart = [], modStart = [];
    let prev = -1, prevMod = -1;
    for (let i = 0; i < bags; i++) {
      const g = bv.getUint16(4 * i, true), m = bv.getUint16(4 * i + 2, true);
      if (g < prev) fail('generator index not ascending');
      if (m < prevMod) fail('modulator index not ascending');   // or every zone could name the same thousands of records
      if (g > genCount || m > modTotal) fail('bag index out of range');
      prev = g; prevMod = m; genStart.push(g); modStart.push(m);
    }
    return (from, to) => {
      if (from < 0 || to < from || to > genStart.length - 1) fail('bag range out of bounds');
      const zones = [];
      for (let z = from; z < to; z++) {
        const gFrom = genStart[z], gTo = genStart[z + 1];
        if (gTo < gFrom || gTo > genCount) fail('generator range out of bounds');
        const gens = [], mods = [];
        for (let g = gFrom; g < gTo; g++) gens.push(gen(g));
        if (z + 1 < modStart.length) for (let m = modStart[z]; m < modStart[z + 1] && m < modTotal; m++) mods.push(mod(m));
        zones.push({ gens, mods });
      }
      return zones;
    };
  };
  const presetZones = zonesOf(pdta.pbag, pdta.pgen, pdta.pmod), ph = dv(pdta.phdr), phCount = records(pdta.phdr, 38);
  for (let i = 0; i + 1 < phCount; i++) {
    const o = 38 * i;
    font.presets.push({ program: ph.getUint16(o + 20, true), bank: ph.getUint16(o + 22, true), zones: presetZones(ph.getUint16(o + 24, true), ph.getUint16(o + 38 + 24, true)) });
  }
  const instZones = zonesOf(pdta.ibag, pdta.igen, pdta.imod), ih = dv(pdta.inst), ihCount = records(pdta.inst, 22);
  for (let i = 0; i + 1 < ihCount; i++) font.instruments.push({ zones: instZones(ih.getUint16(22 * i + 20, true), ih.getUint16(22 * (i + 1) + 20, true)) });
  const sh = dv(pdta.shdr), shCount = records(pdta.shdr, 46);
  for (let i = 0; i + 1 < shCount; i++) {
    const o = 46 * i, type = sh.getUint16(o + 44, true);
    if (type & 0x10) fail('an SF3 font (Ogg Vorbis samples) is not played in the browser');
    font.samples.push({
      start: sh.getUint32(o + 20, true), end: sh.getUint32(o + 24, true), loopStart: sh.getUint32(o + 28, true), loopEnd: sh.getUint32(o + 32, true),
      rate: sh.getUint32(o + 36, true), originalPitch: sh.getUint8(o + 40), pitchCorrection: sh.getInt8(o + 41),
    });
  }
  return font;
}

const find = (zone, oper) => { for (const g of zone.gens) if (g.oper === oper) return g; return null; };
const same = (a, b) => a.source === b.source && a.destination === b.destination && a.amountSource === b.amountSource;

/** Sf2Modulators.Merge: each later layer replaces the same modulators of the earlier ones and adds the others. */
function merge(...layers) {
  const list = [];
  for (const layer of layers) {
    for (const mod of layer) {
      const at = list.findIndex((m) => same(m, mod));
      if (at >= 0) list[at] = { ...mod }; else list.push({ ...mod });
    }
  }
  return list;
}

// Sf2Program.Link: a modulator whose destination is another modulator names it by its place in its zone; the resolved list has other places
function link(resolved, ...zones) {
  for (const zone of zones) {
    if (!zone) continue;
    for (const mod of zone) {
      if ((mod.destination & 0x8000) === 0) continue;
      const target = mod.destination & 0x7FFF;
      if (target >= zone.length) continue;
      const from = resolved.findIndex((m) => same(m, mod)), to = resolved.findIndex((m) => same(m, zone[target]));
      if (from >= 0 && to >= 0 && from !== to) resolved[from] = { ...resolved[from], linkTarget: to };
    }
  }
}

function range(zones, oper) {
  let lo = 0, hi = 127;
  for (const zone of zones) {
    const g = find(zone, oper);
    if (!g) continue;
    const gLo = g.raw & 0xFF, gHi = (g.raw >> 8) & 0xFF;
    if (gLo > gHi || gHi > 127) fail('SoundFont key or velocity range is malformed');
    lo = Math.max(lo, gLo); hi = Math.min(hi, gHi);
  }
  return lo > hi ? null : [lo, hi];
}

/** Whether the font has a preset. */
export const hasPreset = (font, bank, program) => font.presets.some((p) => p.bank === bank && p.program === program);

/**
 * The preset a gm block plays (SamplerRenderers.Gm.PlanOf): bank 128 for channel 10 at bank 0; when the font lacks it, the drum kit 128:0 on channel 10,
 * else the program of bank 0, else 0:0. Returns { bank, program, warning } (warning '' when the asked preset was there).
 */
export function choosePreset(font, bankNumber, program, channel) {
  let bank = channel === 9 && bankNumber === 0 ? 128 : bankNumber, prog = program;
  if (hasPreset(font, bank, prog)) return { bank, program: prog, warning: '' };
  if (channel === 9 && hasPreset(font, 128, 0)) [bank, prog] = [128, 0];
  else if (hasPreset(font, 0, program)) bank = 0;
  else if (hasPreset(font, 0, 0)) [bank, prog] = [0, 0];
  else fail(`SoundFont preset bank ${bankNumber}, program ${program} is unavailable and no GM fallback exists`);
  return { bank, program: prog, warning: `SoundFont preset bank ${bankNumber}, program ${program} is unavailable; using bank ${bank}, program ${prog}.` };
}

/** Sf2Program.Resolve: the playable regions of a preset, each { sample, keyLo, keyHi, velLo, velHi, root, tune, start, end, loopStart, loopEnd, loop, ... }. */
export function resolvePreset(font, bankNumber, program) {
  const preset = font.presets.find((p) => p.bank === bankNumber && p.program === program);
  if (!preset) fail(`SoundFont preset bank ${bankNumber}, program ${program} is unavailable`);
  const presetGlobal = preset.zones.find((z) => !find(z, 41)) || null, result = [];
  for (const presetZone of preset.zones.filter((z) => find(z, 41))) {
    const presetZones = presetGlobal ? [presetGlobal, presetZone] : [presetZone];
    const instrument = font.instruments[find(presetZone, 41).amount];
    if (!instrument) fail('SoundFont instrument index is invalid');
    const instGlobal = instrument.zones.find((z) => !find(z, 53)) || null;
    for (const instZone of instrument.zones.filter((z) => find(z, 53))) {
      const zones = [...presetZones, ...(instGlobal ? [instGlobal] : []), instZone];
      const sampleIndex = find(instZone, 53).amount, sample = font.samples[sampleIndex];
      if (!sample) fail('SoundFont sample index is invalid');
      const keys = range(zones, 43), vels = range(zones, 44);
      if (!keys || !vels) continue;
      const gens = new Int32Array(61);
      for (let oper = 0; oper < 61; oper++) {
        let value = (find(instZone, oper) ?? (instGlobal && find(instGlobal, oper)))?.amount ?? defaultGen(oper);
        const offset = INSTRUMENT_ONLY.has(oper) ? null : (find(presetZone, oper) ?? (presetGlobal && find(presetGlobal, oper)));
        if (offset) value += offset.amount;
        gens[oper] = value;
      }
      const start = sample.start + gens[0] + gens[4] * 32768, end = sample.end + gens[1] + gens[12] * 32768;
      let loopStart = sample.loopStart + gens[2] + gens[45] * 32768, loopEnd = sample.loopEnd + gens[3] + gens[50] * 32768;
      if (start < sample.start || end <= start || end > sample.end) fail('SoundFont sample generator range is invalid');
      if (sample.rate < 1000 || sample.rate > 384000) fail('SoundFont sample rate is invalid');
      const loopMode = gens[54];
      let loop = loopMode === 1 || loopMode === 3;
      const invalidLoop = loop && (loopStart < start || loopEnd > end || loopEnd <= loopStart);
      if (invalidLoop) loop = false;
      if (!loop) { loopStart = start; loopEnd = end; }
      const instMods = merge(DEFAULT_MODS, instGlobal?.mods ?? [], instZone.mods), presetMods = merge(presetGlobal?.mods ?? [], presetZone.mods);
      link(instMods, instGlobal?.mods, instZone.mods);
      link(presetMods, presetGlobal?.mods, presetZone.mods);
      for (const m of presetMods) if (m.linkTarget >= 0) m.linkTarget += instMods.length;
      result.push({
        sample: sampleIndex, keyLo: keys[0], keyHi: keys[1], velLo: vels[0], velHi: vels[1],
        root: Math.max(0, Math.min(127, gens[58] >= 0 ? gens[58] : sample.originalPitch)),
        tune: sample.pitchCorrection + gens[51] * 100 + gens[52], start, end, loopStart, loopEnd, loop, invalidLoop,
        filterCents: Math.max(1500, Math.min(13500, gens[8])), panPermille: Math.max(-500, Math.min(500, gens[17])),
        gens, mods: [...instMods, ...presetMods],
      });
    }
  }
  if (result.length === 0) fail('SoundFont preset has no playable sample zones');
  return result;
}

/** Sf2Bank.ReadSampleFrames: one sample with all its bits (16-bit frames shifted up by extraBits with the sm24 byte below), read once per font. */
export function sampleFrames(font, index) {
  let frames = font.frames.get(index);
  if (frames) return frames;
  const s = font.samples[index];
  if (!s) fail('sample index out of range');
  if (s.end < s.start || s.end > font.smpl.length) fail('sample range outside the data chunk');
  frames = new Int32Array(s.end - s.start);
  if (font.sm24) for (let i = 0; i < frames.length; i++) frames[i] = font.smpl[s.start + i] * 256 + font.sm24[s.start + i];
  else for (let i = 0; i < frames.length; i++) frames[i] = font.smpl[s.start + i];
  font.frames.set(index, frames);
  return frames;
}
