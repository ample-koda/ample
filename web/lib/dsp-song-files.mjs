// The files a conformance song copies into its project (params.copyFiles: path in the project -> path in the repository), read as bytes for the browser twins. Node only. @ample:dsp-song-files
const fs = globalThis.process?.getBuiltinModule?.('node:fs');
const ROOT = new URL('../../', import.meta.url);

/** { 'path in the project': Uint8Array } of the files of a conformance song. */
export function songFiles(params) {
  if (!fs) throw new Error('The files of a conformance song are read in Node.');
  return Object.fromEntries(Object.entries(params.copyFiles ?? {}).map(([name, from]) => [name, new Uint8Array(fs.readFileSync(new URL(from, ROOT)))]));
}
