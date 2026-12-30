// The .ampledrum file of a drum-voice block (NT9): the twin of Ample.Language.DrumVoiceFile. Extract moves the voice sections of a block to a file and puts a
// file line in their place, Embed does the opposite, and reading a file is untrusted (a size cap, only voice sections, a cap on their number). Extract followed
// by Embed gives the same song text. Shared corpus: spec-tests/drum-voice/file.json. Pure, tested without a DOM. @ample:drum-voice-file
import { readSection, sectionStart } from './sections.mjs';
import { asLines } from './one-line-block.mjs';

export const MAX_BYTES = 256 * 1024;
export const MAX_VOICES = 256;
export const defaultPath = (block) => `drums/${block}.ampledrum`;
/** Whether a path may be a drum voice file: relative and ending in .ampledrum (twin of DrumVoiceFile.IsPath). */
/** Which of Extract and Embed an editor offers (twin of DrumVoiceFile.Actions): Extract with voices and no file, Embed with a file; and why Embed is off. */
export function drumVoiceActions(voices, file) {
  const reads = !!String(file ?? '').trim();
  return { extract: voices > 0 && !reads, embed: reads, embedOff: reads ? null : 'Embed in the song is off: the voices are already in the song (it copies the voices of a .ampledrum file).' };
}

export const isPath = (path) => !!String(path ?? '').trim() && !/^([A-Za-z]:)?[\\/]/.test(path) && /\.ampledrum$/i.test(path);
const linesOf = (text) => String(text ?? '').replace(/\r\n/g, '\n').split('\n');
const indentOf = (line) => line.length - line.trimStart().length;

/** The voice sections of the block whose header is on headerLine (0-based), its file line and the line of its closing brace, in `lines` (a block on one line over several). */
export function blockVoices(text, headerLine) {
  const { lines } = asLines(linesOf(text), headerLine), blockIndent = indentOf(lines[headerLine] ?? ''), voices = [];
  let file = null, close = lines.length - 1;
  for (let i = headerLine + 1; i < lines.length; i++) {
    const trimmed = lines[i].trim();
    if (trimmed === '}' && indentOf(lines[i]) === blockIndent) { close = i; break; }
    if (sectionStart(trimmed)) {
      const read = readSection(lines, i, indentOf(lines[i]));
      if (read.section.kind === 'voice') voices.push(read.section);
      i = read.endLine;
    } else if (/^\s*file\s/.test(lines[i])) file = { line: i, value: trimmed.slice(4).trim().replace(/^"|"$/g, '') };
  }
  return { lines, voices, file, close };
}

/** Moves the voices of the block to a file (twin of DrumVoiceFile.Extract): { song, file } or { error }. */
export function extractVoices(text, headerLine, path, blockName = 'the block') {
  const { lines, voices, file } = blockVoices(text, headerLine);
  if (!voices.length) return { error: `${blockName} keeps no voices in the song.` };
  if (file) return { error: `${blockName} already reads a file; embed it first.` };
  const first = Math.min(...voices.map((v) => v.line)), last = Math.max(...voices.map((v) => v.closeLine));
  for (let i = first; i <= last; i++) {
    const inVoice = voices.some((v) => i >= v.line && i <= v.closeLine), t = lines[i].trim();
    if (!inVoice && t && !t.startsWith('#')) return { error: `the voices of ${blockName} do not stand together (line ${i + 1}); put them next to each other first.` };
  }
  const indent = voices.sort((a, b) => a.line - b.line)[0].column;
  const fileText = lines.slice(first, last + 1).map((l) => l.slice(Math.min(indent, indentOf(l)))).join('\n') + '\n';
  const value = /^[A-Za-z0-9_./:@+-]+$/.test(path) ? path : `"${path.replace(/\\/g, '\\\\').replace(/"/g, '\\"')}"`;
  return { song: [...lines.slice(0, first), ' '.repeat(indent) + 'file ' + value, ...lines.slice(last + 1)].join('\n'), file: fileText };
}

/** Reads a drum voice file (twin of DrumVoiceFile.Read): { voices, problems }. */
export function readVoiceFile(fileText) {
  const voices = [], problems = [];
  if (String(fileText ?? '').length > MAX_BYTES) return { voices, problems: [`the file is larger than ${MAX_BYTES / 1024} KB`] };
  const lines = linesOf(fileText);
  for (let i = 0; i < lines.length; i++) {
    const t = lines[i].trim();
    if (!t || t.startsWith('#')) continue;
    if (sectionStart(t) !== 'voice') { problems.push(`line ${i + 1}: a drum voice file holds only voice sections (voice kick { preset 808-kick })`); break; }
    const read = readSection(lines, i, indentOf(lines[i]));
    if (read.problems.length) { problems.push(`line ${read.problems[0].line + 1}: ${read.problems[0].message}`); break; }
    if (read.section.label == null) { problems.push(`line ${i + 1}: a voice has a name (voice kick { ... })`); break; }
    if (voices.some((v) => v.label.toLowerCase() === read.section.label.toLowerCase())) { problems.push(`line ${i + 1}: the voice ${read.section.label} is written twice`); break; }
    voices.push(read.section);
    if (voices.length > MAX_VOICES) { problems.push(`the file holds more than ${MAX_VOICES} voices`); break; }
    i = read.endLine;
  }
  return { voices, problems };
}

/** Copies the voices of a file into the block in place of its file line (twin of DrumVoiceFile.Embed): { song } or { error }. */
export function embedVoices(text, headerLine, fileText, blockName = 'the block') {
  const { lines, voices, file } = blockVoices(text, headerLine);
  if (!file) return { error: `${blockName} reads no file.` };
  const read = readVoiceFile(fileText);
  if (read.problems.length) return { error: read.problems[0] };
  const own = new Set(voices.filter((v) => v.label != null).map((v) => v.label.toLowerCase()));
  const twice = read.voices.find((v) => own.has(v.label.toLowerCase()));
  if (twice) return { error: `${blockName} has a voice ${twice.label} of its own; the file has one too.` };
  const pad = ' '.repeat(indentOf(lines[file.line]));
  const body = linesOf(String(fileText).replace(/[\r\n]+$/, '')).map((l) => (l.length === 0 ? '' : pad + l));
  return { song: [...lines.slice(0, file.line), ...body, ...lines.slice(file.line + 1)].join('\n') };
}
