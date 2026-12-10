// Writes the user data files of the macro conformance songs (web/lib/dsp-references.mjs): a terrain, a wavetable bank and a 32-voice .syx
// bank. Deterministic: run again to get the same bytes.   node tools/dsp-fixtures/make-macro-data.mjs
import { writeFileSync } from 'node:fs';
import { loadNodeTables } from '../../web/lib/macro-tables.mjs';

const here = (name) => new URL(name, import.meta.url);

// 64 x 64 signed bytes: a ridge across a slope
const terrain = new Uint8Array(4096);
for (let y = 0; y < 64; y++) {
  for (let x = 0; x < 64; x++) terrain[y * 64 + x] = Math.round(100 * Math.sin(x * 0.2) * Math.cos(y * 0.15) + (x - 32) * 0.8) & 0xff;
}
writeFileSync(here('macro-terrain.bin'), terrain);

// 64 wave numbers (the 15 waves of the file are 192-206), then the 15 waves: 132 16-bit samples each, integrated
const bank = new Uint8Array(4096), view = new DataView(bank.buffer);
for (let i = 0; i < 64; i++) bank[i] = i % 2 === 0 ? 192 + ((i / 2) % 15) : (i * 3) % 192;
for (let w = 0; w < 15; w++) {
  let sum = 0;
  for (let n = 0; n < 132; n++) {
    view.setInt16(64 + (w * 132 + n) * 2, Math.max(-32768, Math.min(32767, Math.round(sum))), true);
    sum += 900 * Math.sin((2 * Math.PI * n * (w + 1)) / 128) * (1 - w / 20);
  }
}
writeFileSync(here('macro-wavetable.bin'), bank);

// the second built-in bank of the six-op engine as a 32-voice .syx: F0 43 00 09 20 00, the page, the checksum, F7
const tables = await loadNodeTables();
const page = tables.fmPatches[1], syx = new Uint8Array(4104);
syx.set([0xF0, 0x43, 0x00, 0x09, 0x20, 0x00]);
syx.set(page.subarray(0, 4096), 6);
let total = 0;
for (let i = 6; i < 4102; i++) total += syx[i];
syx[4102] = (-total) & 0x7F;
syx[4103] = 0xF7;
writeFileSync(here('macro-bank.syx'), syx);
console.log('macro-terrain.bin, macro-wavetable.bin, macro-bank.syx');
