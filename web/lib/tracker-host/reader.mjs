// Reads tracker music in the browser: a text with its samples, or a module file. The twin of TryLoadText and Module in src/Ample.Audio/Tracker/TrackerFiles.cs.
// The core asks for a sample while it reads and cannot wait, so a text is read again after the files that it asked for have come in; they are kept for the next time.
// fetchBytes(path) gives the bytes of a file of the project as a Uint8Array, or null when it is not there.
import { trackerDependencies, trackerFormats, trackerText } from '../tracker/index.mjs';
import { TrackerLimitsK } from '../tracker/model/limits.mjs';
import { expandFill, hasFill } from './fill.mjs';
import { beside, folderOf, samplesOf } from './paths.mjs';
import { namesOf } from './settings.mjs';

const ERROR = 2;
/** The files that are kept for the next reading, in bytes. */
const KEPT = 192 * 2 ** 20;
const MOST_ROUNDS = 4;

/** Whether bytes are a FLAC file; the browser core reads WAV only. */
const isFlac = (bytes) => bytes.length > 4 && bytes[0] === 0x66 && bytes[1] === 0x4c && bytes[2] === 0x61 && bytes[3] === 0x43;
/** What stands in the text in place of a file that is not there: the core then plays a silent sample. */
const NOTHING = new Uint8Array(0);

const refused = (message, issues = [], fill = null, missing = []) => ({ module: null, fill, issues, message, missing });

export class TrackerReader {
  #files = new Map(); #size = 0; #fetch; #limits; #flac = new Set();

  constructor(fetchBytes, limits = TrackerLimitsK.Server) {
    this.#fetch = fetchBytes;
    this.#limits = limits;
  }

  get limits() { return this.#limits; }

  /** Files that a change has just made are known at once; their bytes replace what was read before. */
  put(path, bytes) {
    const old = this.#files.get(path);
    this.#size += (bytes?.length ?? 0) - (old?.length ?? 0);
    this.#files.delete(path);
    this.#files.set(path, bytes);
    for (const [name, kept] of this.#files) {
      if (this.#size <= KEPT || name === path) break;
      this.#files.delete(name);
      this.#size -= kept?.length ?? 0;
    }
  }

  /** A file changed on the disk, or (without a path) every file may have. */
  forget(path = null) {
    if (path === null) { this.#files.clear(); this.#size = 0; return; }
    this.#size -= this.#files.get(path)?.length ?? 0;
    this.#files.delete(path);
  }

  /** The samples that are here now, as the core asks for them: a function of a path in the text, next to a folder first and then from the project. */
  samples(folder, asked = null) {
    return (path) => {
      const places = [...new Set([beside(folder, path), beside('', path)])].filter((p) => p !== null);
      for (const place of places) {
        if (!this.#files.has(place)) asked?.add(place);
        else if (this.#files.get(place)) return this.#files.get(place);
      }
      return null;
    };
  }

  // why a sample cannot be used: it is a FLAC file that nothing here can decode, or it is not there
  #gone(name, places, sentence, sample = 0) {
    return places.some((p) => this.#flac.has(p))
      ? { code: 'AMP5816', name, sample, sentence: `The sample "${name}" is a FLAC file, which cannot be decoded here; use a WAV file.` }
      : { code: 'AMP5811', name, sample, sentence };
  }

  async #bring(paths, signal) {
    await Promise.all([...paths].map(async (path) => {
      const bytes = await this.#fetch(path, signal);
      const flac = bytes !== null && bytes !== undefined && isFlac(bytes);
      if (flac) this.#flac.add(path); else this.#flac.delete(path);
      this.put(path, bytes && !flac && bytes.length <= this.#limits.maxFileBytes ? bytes : null);
    }));
    signal?.throwIfAborted();
  }

  /** Reads with whatever is asked for on the way: work(samples) is run again until it asks for nothing new. */
  async withSamples(folder, work, signal = null) {
    let result = null;
    for (let round = 0; round < MOST_ROUNDS; round++) {
      const asked = new Set();
      result = work(this.samples(folder, asked));
      if (asked.size === 0) break;
      await this.#bring(asked, signal);
    }
    return result;
  }

  /** Reads a text. folder: where it stands; samples: the folder with the outside samples; song: the helpers of the song for its fill lines, or null. */
  async text(text, { folder = '', samples = '', song = null, signal = null } = {}) {
    if (!trackerText.looksLike(text)) return refused('This is no tracker text: its first line is not "tracker 1".');
    const fill = hasFill(text) ? expandFill(text, song) : null, wrong = fill?.issues.find((i) => i.severity === 'error');
    if (wrong) return refused(`A fill line cannot be worked out, line ${wrong.line + 1}: ${wrong.message} (${wrong.code})`, [], fill);
    const parsed = await this.withSamples(folder, (source) => {
      const gone = new Map();
      const result = trackerText.parse(fill?.text ?? text, (path) => {
        const bytes = source(path);
        if (bytes) { gone.delete(path); return bytes; }
        gone.set(path, this.#gone(path, [beside(folder, path), beside('', path)], `The sample "${path}" is not in the project.`));
        return NOTHING;
      }, this.#limits, signal);
      return { ...result, gone };
    }, signal);
    const error = parsed.issues.find((i) => i.severity === ERROR);
    if (!parsed.module || error) {
      const where = error?.place.line > 0 ? `, line ${error.place.line}` : '';
      return refused(`The text cannot be read${where}: ${error?.message ?? 'it has no music'}${error ? ` (${error.code})` : ''}`, parsed.issues, fill, [...parsed.gone.values()]);
    }
    return this.#finished(parsed.module, parsed.issues, fill, [...parsed.gone.values()], samples, signal);
  }

  /** Reads a module file. */
  async moduleFile(bytes, path, signal = null) {
    const read = trackerFormats.read(bytes, this.#limits, signal);
    if (!read.module) {
      const first = read.issues.find((i) => i.severity === ERROR);
      return refused(`"${path}" cannot be read as a module${first ? `: ${first.message} (${first.code})` : '.'}`, read.issues);
    }
    return { ...await this.#finished(read.module, read.issues, null, [], samplesOf(path), signal), sniff: trackerFormats.sniff(bytes) };
  }

  /**
   * The music of a block in a song: { file, source, samples, name }, the texts of its parameters. A file is a tracker text or a module; source stands in the song itself.
   */
  async block({ file = '', source = '', samples = '', name = '', song = null }, signal = null) {
    if (source.trim() !== '') return this.text(source, { folder: '', samples: samples || samplesOf(name), song, signal });
    if (file === '') return refused(`"${name}" has no music: write file or source.`);
    const path = beside('', file);
    if (path === null) return refused(`"${file}" is not a path inside the project.`);
    this.forget(path);   // the file of the music is read again every time: it is what a person edits
    await this.#bring([path], signal);
    const bytes = this.#files.get(path);
    if (!bytes) return refused(`"${path}" is not in the project.`);
    if (trackerFormats.sniff(bytes)) return this.#withFolder(await this.moduleFile(bytes, path, signal), samples, signal);
    return this.text(new TextDecoder().decode(bytes), { folder: folderOf(path), samples: samples || samplesOf(path), song, signal });
  }

  // a block may name another folder for the samples that a module keeps outside itself
  async #withFolder(load, samples, signal) {
    return load.module && samples !== '' && load.missing.length > 0
      ? { ...await this.#finished(load.module, load.issues, load.fill, [], samples, signal), sniff: load.sniff } : load;
  }

  async #finished(module, issues, fill, missing, samples, signal) {
    const sounds = trackerDependencies.outside(module, this.#limits);
    // a text names a file; the place that wants it is the first sample with that file, and Compatibility puts another one there
    const gone = missing.map((m) => ({ ...m, sample: module.samples.findIndex((s) => s?.textPath === m.name) + 1 }));
    for (const outside of trackerDependencies.samples(module)) {
      const path = beside(samples, outside.safeName);
      if (path !== null && !this.#files.has(path)) await this.#bring([path], signal);
      const bytes = path === null ? null : this.#files.get(path);
      let why = `is not in "${samples}"`;
      if (bytes) {
        try {
          sounds.put(outside.sample, outside.safeName, bytes);
          continue;
        } catch (error) {
          why = `cannot be used: ${error.message}`;
        }
      }
      gone.push(this.#gone(outside.safeName, [path], `The sample "${outside.safeName}" ${why}.`, outside.sample));
    }
    return { module: sounds.module, fill, issues, message: null, missing: gone };
  }
}

/** What prepareTracker takes of a reading. */
export const loadedOf = (load) => ({ module: load.module, names: namesOf(load.module), missing: load.missing ?? [] });
