// The data files built into AMPLE that a browser twin needs (the macro tables, the modal samples, the ePiano waves, the mda-piano waves): each from its own fixed route (no path from the song or the
// project), refused above a size cap and when its SHA-256 is not the one this page expects, fetched once per page. Twin of TwinDataFile.cs. @ample:twin-data

/** The files: route, SHA-256 of the file in the repository (twin-data.test.mjs fails when a file changes and this does not), and the most bytes allowed. */
export const TWIN_DATA = {
  'macro-tables': {
    url: '/api/macro/tables', file: 'src/Ample.Audio/Mutable/Plaits/PlaitsTables.bin',
    sha256: 'dffc63334502f601892925511c987c20a823718960c697788e1bbd57c25a08a1', maxBytes: 256 * 1024,
  },
  'modal-samples': {
    url: '/api/modal/samples', file: 'src/Ample.Audio/Instruments/ModalSamples.bin',
    sha256: '9af8f14ef19a56d0c8ea17012bca3cda368a73f76396070175f2b8ab93f5b3ae', maxBytes: 512 * 1024,
  },
  'epiano-waves': {
    url: '/api/epiano/waves', file: 'src/Ample.Audio/Instruments/MdaEPianoWaves.bin',
    sha256: '72a64154e4878607bc72d6d355c06369d4376ca37b8a4c5541c51fa84caf070a', maxBytes: 1024 * 1024,
  },
  'mda-piano-waves': {
    url: '/api/mda-piano/waves', file: 'src/Ample.Audio/Instruments/MdaPianoWaves.bin',
    sha256: '2a3d61a54f25b90508d61f997eab9ecd3e24268f8913241c8ea0a5fe679d3944', maxBytes: 1200 * 1024,
  },
};

const hex = (bytes) => Array.from(new Uint8Array(bytes), (b) => b.toString(16).padStart(2, '0')).join('');

/** Checks the bytes of a file: not empty, at most its cap, the expected SHA-256. Returns a Uint8Array or throws. */
export async function checkTwinData(name, buffer, subtle = globalThis.crypto?.subtle) {
  const entry = TWIN_DATA[name];
  if (!entry) throw new Error(`no twin data called ${name}`);
  const bytes = new Uint8Array(buffer);
  if (bytes.byteLength === 0 || bytes.byteLength > entry.maxBytes) throw new Error(`the ${name} have ${bytes.byteLength} bytes (at most ${entry.maxBytes})`);
  if (!subtle) throw new Error(`the ${name} cannot be checked here (no SHA-256)`);
  if (hex(await subtle.digest('SHA-256', bytes)) !== entry.sha256) throw new Error(`the ${name} from the server do not match this page (another AMPLE version?)`);
  return bytes;
}

const loaded = new Map();
/** The checked bytes of a file, fetched once per page (a failed fetch is tried again next time). */
export function loadTwinData(name, token, fetchImpl = globalThis.fetch, signal = undefined) {
  const entry = TWIN_DATA[name];
  if (!entry) return Promise.reject(new Error(`no twin data called ${name}`));
  if (!loaded.has(name)) {
    loaded.set(name, (async () => {
      const response = await fetchImpl(entry.url, { headers: { 'X-Ample-Token': token } });
      if (!response.ok) throw new Error(`the ${name} are not available (${response.status})`);
      const declared = Number(response.headers?.get?.('content-length'));
      if (Number.isFinite(declared) && declared > entry.maxBytes) throw new Error(`the ${name} have ${declared} bytes (at most ${entry.maxBytes})`);
      return checkTwinData(name, await response.arrayBuffer());
    })().catch((error) => { loaded.delete(name); throw error; }));
  }
  signal?.throwIfAborted();
  return loaded.get(name);
}

/** Output samples an instrument twin renders past the range, so a resampler and a note-off cut by the next note see what the full take sees. */
export const PAD_FRAMES = 4096;

/** The frames an instrument twin renders: from bar 1 to the end of the range, plus PAD_FRAMES, but never past the end of the song. */
export function renderFramesFromBarOne({ firstBar, bars, samplesPerBar, songBars = null }) {
  const end = (firstBar - 1 + bars) * samplesPerBar;
  const songEnd = Number.isInteger(songBars) && songBars > 0 ? songBars * samplesPerBar : Infinity;
  return Math.max(end, Math.min(end + PAD_FRAMES, songEnd));
}

/** The names of the enabled links into a block that are among `inputs`. */
export const connectedOf = (inputs, connected) => inputs.filter((name) => connected.includes(name));
