// Twin of src/Ample.Audio/Mutable/Plaits/PlaitsTables.cs: reads the same PlaitsTables.bin (the tables of plaits/resources.cc, MIT, made by
// tools/gen-mutable-tables.mjs). Format, little endian: "MUTB", int32 count; per table: uint8 name length, name, uint8 type, int32 length, values.

let loaded = null;

/** Parses the bytes of PlaitsTables.bin into { name: typed array }. */
export function parseTables(bytes) {
  const view = new DataView(bytes.buffer, bytes.byteOffset, bytes.byteLength);
  const text = (at, n) => String.fromCharCode(...bytes.subarray(at, at + n));
  if (text(0, 4) !== 'MUTB') throw new Error('PlaitsTables.bin: not a table file');
  const count = view.getInt32(4, true), tables = {};
  let at = 8;
  for (let t = 0; t < count; t++) {
    const nameLength = bytes[at++], name = text(at, nameLength);
    at += nameLength;
    const type = bytes[at++], length = view.getInt32(at, true);
    at += 4;
    const size = [4, 1, 2, 1, 2, 4][type], values = new [Float32Array, Uint8Array, Int16Array, Int8Array, Uint16Array, Int32Array][type](length);
    for (let i = 0; i < length; i++, at += size) {
      values[i] = type === 0 ? view.getFloat32(at, true) : type === 1 ? bytes[at] : type === 2 ? view.getInt16(at, true)
        : type === 3 ? view.getInt8(at) : type === 4 ? view.getUint16(at, true) : view.getInt32(at, true);
    }
    tables[name] = values;
  }
  return tables;
}

/** The tables in the shape of PlaitsTables.cs. */
export function shapeTables(all) {
  return {
    sine: all.lut_sine, fmFrequencyQuantizer: all.lut_fm_frequency_quantizer, fold: all.lut_fold, fold2: all.lut_fold_2, stiffness: all.lut_stiffness,
    svfShift: all.lut_svf_shift, downsampler4xFir: all.lut_4x_downsampler_fir, lpcExcitationPulse: all.lut_lpc_excitation_pulse,
    waveshapers: [all.lut_ws_inverse_tan, all.lut_ws_inverse_sin, all.lut_ws_linear, all.lut_ws_bump, all.lut_ws_double_bump, all.lut_ws_double_bump],
    integratedWaves: all.wav_integrated_waves,
    fmPatches: [all.syx_bank_0, all.syx_bank_1, all.syx_bank_2],
    lpcWordBanks: [all.bank_0, all.bank_1, all.bank_2, all.bank_3, all.bank_4],
  };
}

/** Sets the tables from the bytes of PlaitsTables.bin (the browser fetches them; node reads the file with loadNodeTables). */
export function setTables(bytes) { loaded = shapeTables(parseTables(bytes)); return loaded; }

/** The tables; throws when none were set. */
export function tables() {
  if (!loaded) throw new Error('macro: the Plaits tables are not loaded (setTables or loadNodeTables first)');
  return loaded;
}

/** Node: reads src/Ample.Audio/Mutable/Plaits/PlaitsTables.bin from the repository. */
export async function loadNodeTables() {
  if (loaded) return loaded;
  const { readFileSync } = await import('node:fs');
  return setTables(new Uint8Array(readFileSync(new URL('../../src/Ample.Audio/Mutable/Plaits/PlaitsTables.bin', import.meta.url))));
}
