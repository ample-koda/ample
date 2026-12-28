// Reading an .ampletx package in the browser (docs/ampletx.md): its song with the files that the song needs, as the files of a Remix project. The package can come from anyone, so nothing in it
// is trusted: every length is checked against the file, every path is cleaned, and every file is compared with its SHA-256 before it is given out. Only the heads of the entries are read at first;
// the bytes of a file are read from the package when they are asked for. Pure functions (no page), tested in Node.

import { cleanZipPath } from './lite-unzip.mjs';
import { sha256 } from '../lib/sha256.mjs';

const FORMAT = 1, MAX_ENTRIES = 20000, MAX_HEAD = 16 << 20, MAX_HEADS = 64 << 20, CHUNK = 1 << 16;
/** The one sound bank that Remix has itself (LitePolicy.SharedBank). */
const SHARED_BANK = 'pack:musescore-general';
/** The roles whose files are no part of the song. */
const LEFT_OUT = new Set(['master-preview', 'settings']);

const damaged = (why) => new Error(`This package is damaged: ${why}`);

export const isPackage = (name) => /\.ampletx$/i.test(name);

/** Reads lines from a Blob without reading the bodies between them: `line()` gives the next line, `skip(n)` jumps over n bytes. */
function headReader(blob) {
  let at = 0, start = 0, held = new Uint8Array(0);
  const decoder = new TextDecoder('utf-8');
  return {
    at: () => at,
    skip(bytes) { at += bytes; },
    async line() {
      const parts = [];
      let length = 0;
      for (;;) {
        if (at < start || at >= start + held.length) {
          if (at >= blob.size) throw damaged('it ends too early.');
          start = at;
          held = new Uint8Array(await blob.slice(at, at + CHUNK).arrayBuffer());
        }
        const from = at - start, end = held.indexOf(10, from), piece = held.slice(from, end < 0 ? held.length : end);
        length += piece.length;
        if (length > MAX_HEAD) throw damaged('a line of it is too long.');
        parts.push(piece);
        at += piece.length + (end < 0 ? 0 : 1);
        if (end < 0) continue;
        const all = new Uint8Array(length);
        let to = 0;
        for (const part of parts) { all.set(part, to); to += part.length; }
        return decoder.decode(all);
      }
    },
  };
}

function objectOf(text, what) {
  let value;
  try { value = JSON.parse(text); } catch { throw damaged(`${what} cannot be read.`); }
  if (value === null || typeof value !== 'object' || Array.isArray(value)) throw damaged(`${what} cannot be read.`);
  return value;
}

const wholeNumber = (value) => Number.isSafeInteger(value) && value >= 0;

/**
 * The package as [{path, role, size, info, read()}], with the path of its song. `read()` gives the bytes, checked against the size and the SHA-256 of the package.
 * @param {Blob} blob
 * @param {number} mostHeads The most bytes that the descriptions of the files may take together.
 */
export async function readPackage(blob, mostHeads = MAX_HEADS) {
  const heads = headReader(blob);
  const tag = /^#AMPLETX (\d+)$/.exec((await heads.line().catch(() => '')).trim());
  if (!tag) throw new Error('This is not an .ampletx package.');
  if (Number(tag[1]) > FORMAT) throw new Error('This package was made by a newer AMPLE: Remix cannot read it yet.');
  if (Number(tag[1]) < 1) throw damaged('its version is not known.');
  const kind = /^#kind (full|derived)\s*$/.exec(await heads.line())?.[1];
  if (!kind) throw damaged('it does not say what kind of package it is.');
  const manifest = await heads.line();
  if (!manifest.startsWith('#manifest ')) throw damaged('its manifest is not there.');
  objectOf(manifest.slice(10), 'the manifest');
  const entries = [], seen = new Set();
  let described = 0;
  for (;;) {
    const start = heads.at(), line = await heads.line();
    if (line === '#endpackage') break;
    if (!line.startsWith('#entry ')) throw damaged('a file in it does not begin where it should.');
    if (entries.length >= MAX_ENTRIES) throw damaged('it holds too many files.');
    described += heads.at() - start;
    if (described > mostHeads) throw damaged('the descriptions of its files are too long together.');
    const head = objectOf(line.slice(7), 'the description of a file');
    const path = typeof head.path === 'string' ? cleanZipPath(head.path) : null;
    if (!path || path !== head.path) throw damaged('a file in it has a name that is not allowed.');
    if (seen.has(path.toLowerCase())) throw damaged(`"${path}" is in it twice.`);
    seen.add(path.toLowerCase());
    const { size, bodyBytes, encoding, role, trailingNewline = false } = head, hash = head.sha256;
    if (!wholeNumber(size) || !wholeNumber(bodyBytes) || typeof role !== 'string' || !['text', 'base64'].includes(encoding) || !/^[0-9a-f]{64}$/.test(hash)) {
      throw damaged(`the description of "${path}" is not right.`);
    }
    const from = heads.at();
    if (from + bodyBytes > blob.size) throw damaged(`"${path}" is longer than the package.`);
    // the size and the body belong together, so a big body is noticed before it is read, also when it says that it is a small file. A text has one mark and at most one
    // more line break for every line, and every line but the last has a byte of its own
    const fits = encoding === 'base64' ? Math.ceil(size / 3) * 4 + Math.ceil(size / 57) === bodyBytes : (bodyBytes > size && bodyBytes <= 2 * size + 2) || (size === 0 && bodyBytes === 0);
    if (!fits) throw damaged(`"${path}" does not have the size that it says.`);
    heads.skip(bodyBytes);
    if (await heads.line() !== '#end') throw damaged(`"${path}" does not end where it should.`);
    const info = head.info !== null && typeof head.info === 'object' ? head.info : {};
    entries.push({
      path, role, size, info, originalPath: typeof head.originalPath === 'string' ? head.originalPath : '',
      async read() {
        const body = new Uint8Array(await blob.slice(from, from + bodyBytes).arrayBuffer());
        const bytes = encoding === 'text' ? textBody(body, trailingNewline === true, path) : base64Body(body, size, path);
        if (bytes.length !== size || await hexOf(bytes) !== hash) throw damaged(`"${path}" is not the file that was put in.`);
        return bytes;
      },
    });
  }

  const songs = entries.filter((e) => e.role === 'song');
  if (songs.length !== 1) throw damaged(songs.length ? 'it holds more than one song.' : 'there is no song in it.');
  return { kind, song: songs[0].path, entries };
}

async function hexOf(bytes) {
  const digest = globalThis.crypto?.subtle ? new Uint8Array(await crypto.subtle.digest('SHA-256', bytes)) : sha256(bytes);   // subtle is not there on a page without https
  return [...digest].map((b) => b.toString(16).padStart(2, '0')).join('');
}

function textBody(body, newline, path) {
  if (body.length === 0) return body;
  if (body[body.length - 1] !== 10) throw damaged(`"${path}" does not end where it should.`);
  // every line is "|" with the text; the marks and, without a line break at the end, the last line break go out
  const out = new Uint8Array(body.length);
  let to = 0, first = true;
  for (const byte of body) {
    if (first) {
      if (byte !== 124) throw damaged(`a line of "${path}" has no mark.`);
      first = false;
      continue;
    }
    out[to++] = byte;
    first = byte === 10;
  }
  return out.slice(0, newline ? to : to - 1);
}

function base64Body(body, size, path) {
  const out = new Uint8Array(size), decoder = new TextDecoder('latin1');
  let to = 0;
  // lines of 76 characters and a line break; a round number of lines at a time
  for (let at = 0; at < body.length; at += 77 * 1024) {
    let text;
    try { text = atob(decoder.decode(body.subarray(at, at + 77 * 1024)).replaceAll('\n', '')); } catch { throw damaged(`"${path}" cannot be read.`); }
    if (to + text.length > size) throw damaged(`"${path}" does not have the size that it says.`);
    for (let i = 0; i < text.length; i++) out[to++] = text.charCodeAt(i);
  }
  return out.subarray(0, to);
}

/**
 * The files of a package as a Remix project has them: [{path, size, read()}], and `names`, what the texts have to call them now. Sounds of an installed pack become files of the project; a sound that
 * is in the package as FLAC keeps that form; the bank that Remix has itself is not taken along.
 */
export function projectFiles(pack) {
  const files = [], names = new Map();
  for (const entry of pack.entries) {
    if (LEFT_OUT.has(entry.role) || entry.originalPath === SHARED_BANK) continue;
    if (entry.path.startsWith('packs/') && entry.originalPath.startsWith('pack:')) {
      names.set(entry.originalPath, entry.path);
      // a set of samples is named by its folder
      const old = entry.originalPath.split('/').slice(0, -1).join('/'), now = entry.path.split('/').slice(0, -1).join('/');
      if (old.length > 'pack:'.length && entry.originalPath.split('/').at(-1) === entry.path.split('/').at(-1)) names.set(old, now);
    }
    if (entry.info.codec === 'flac' && typeof entry.info.decodedPath === 'string') names.set(entry.info.decodedPath, entry.path);
    files.push(entry);
  }
  return { files, names };
}

/** A text with the new names of its files. Only a whole name counts (between spaces, quotes, brackets, commas or an equals sign), never a part of a longer one, and comments stay as they are. */
export function renamed(text, names) {
  if (names.size === 0) return text;
  return text.split('\n').map((line) => (line.trimStart().startsWith('#') ? line
    : line.replace(/"[^"]*"|[^\s"'=(),[\]{}]+/g, (word) => (word.length > 1 && word.startsWith('"')
      ? `"${names.get(word.slice(1, -1)) ?? word.slice(1, -1)}"` : names.get(word) ?? word)))).join('\n');
}
