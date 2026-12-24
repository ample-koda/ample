// The text form in JavaScript, over the same corpus as TextTests.cs.
import test from 'node:test';
import assert from 'node:assert/strict';
import { assertExpect, corpusJson, files, moduleOf } from './tracker-fixtures.mjs';
import { trackerDependencies } from '../tracker/index.mjs';
import { cellCodec, trackerEffects, trackerImport, trackerText } from '../tracker/text/facade.mjs';
import { TrackerColumn, TrackerTokenKind } from '../tracker/text/options.mjs';
import { numParse, numShortest32 } from '../tracker/foundations/num.mjs';
import { int32BitsToSingle, singleToInt32Bits } from '../tracker/base.mjs';
import { effectLettersAll, effectLettersHas, effectLettersHasVolume, effectLettersIsNumbered, effectLettersVolumeMax } from '../tracker/formats/effect-letters.mjs';
import { moduleDifferenceFind } from '../tracker/model/difference.mjs';
import { moduleFactsContentHash } from '../tracker/model/module.mjs';
import { TrackerEffect, VolumeCommand, trackerCell } from '../tracker/model/cell.mjs';
import { TrackerFormat, TrackerSeverity } from '../tracker/model/enums.mjs';

const texts = corpusJson('text.json');
const bytesOfBase64 = (text) => new Uint8Array(Buffer.from(text, 'base64'));
const sounds = (path) => (path in texts.files ? { wav: bytesOfBase64(texts.files[path]), sha256: '' } : null);
const read = (text, previous = null) => trackerText.parse(text, sounds, undefined, null, previous);
const said = (issues) => issues.map((i) => `${i.severity} ${i.code} ${i.place.line}:${i.place.column} ${i.message}`).join('\n');
const formatOf = (word) => TrackerFormat[Object.keys(TrackerFormat).find((k) => k.toLowerCase() === word)];

function assertComesBack(module) {
  const made = trackerImport.toText(module, 'sounds');
  const kept = new Map(made.files.map((f) => [f.path, f.bytes]));
  assert.equal(kept.size, made.files.length);
  const back = trackerText.parse(made.text, (p) => (kept.has(p) ? { wav: kept.get(p), sha256: '' } : null));
  assert.ok(back.module, said(back.issues));
  assert.equal(moduleDifferenceFind(module, back.module).map((d) => d.what).join('\n'), '');
  const again = trackerImport.toText(back.module, 'sounds');
  assert.equal(again.text, made.text);
  assert.equal(again.files.map((f) => f.path).join(), made.files.map((f) => f.path).join());
  for (let i = 0; i < made.files.length; i++) assert.equal(Buffer.compare(Buffer.from(made.files[i].bytes), Buffer.from(again.files[i].bytes)), 0);
  assert.equal(moduleFactsContentHash(back.module), moduleFactsContentHash(module));
  assert.equal(trackerText.formatText(made.text), made.text);
}

test('KT-01 a page gives the bytes of a file as they are', () => {
  const path = Object.keys(texts.files)[0], text = `tracker 1\nformat it\nsample 1 "x" file "${path}"\n`;
  const plain = trackerText.parse(text, (p) => (p === path ? bytesOfBase64(texts.files[p]) : undefined)), named = trackerText.parse(text, sounds);
  assert.ok(plain.module, said(plain.issues));
  assert.ok(plain.module.samples[0].frames > 0);
  assert.equal(moduleFactsContentHash(plain.module), moduleFactsContentHash(named.module));
  const gone = trackerText.parse(text, () => undefined);
  assert.ok(gone.issues.some((i) => i.code === 'AMP7021'), said(gone.issues));
  const without = trackerText.parse(`${text.trimEnd()} sha256=${'0'.repeat(64)} loop 0..900\n`, () => new Uint8Array(0));
  assert.deepEqual([without.issues.filter((i) => i.severity === TrackerSeverity.Error).length, without.module?.samples[0].missing, without.module?.samples[0].frames], [0, true, 0]);
  const outside = trackerText.parse('tracker 1\nformat it\nsample 1 "x" external "x.wav"\n').module;
  const filled = trackerDependencies.withSample(outside, 1, bytesOfBase64(texts.files[path]));
  assert.deepEqual([filled.samples[0].frames, filled.samples[0].missing], [plain.module.samples[0].frames, false]);
});

for (const one of texts.good) {
  test(`KT-01 ${one.name}`, () => {
    const r = read(one.text);
    assert.ok(r.module, said(r.issues));
    assertExpect(one.expect, r.module);
    for (const code of one.issues ?? []) assert.ok(r.issues.some((i) => i.code === code), code);
    assertComesBack(r.module);
    assert.equal(moduleDifferenceFind(r.module, read(trackerText.formatText(one.text)).module).length, 0);
  });
}

for (const file of files.files) test(`KT-01 ${file.name} goes into a text and comes back`, () => assertComesBack(moduleOf(file.name)));

for (const [list, severity] of [[texts.bad, TrackerSeverity.Error], [texts.warn, TrackerSeverity.Warning]]) {
  list.forEach((one, n) => test(`KT-02 ${one.code} ${n} is told with its place`, () => {
    const r = read(one.text);
    assert.equal(r.module === null, severity === TrackerSeverity.Error);
    for (const [line, column] of one.places) {
      const found = r.issues.some((i) => i.code === one.code && i.severity === severity && i.place.line === line && i.place.column === column);
      assert.ok(found, `${one.text}\nwanted ${one.code} at ${line}:${column}, found:\n${said(r.issues)}`);
    }
  }));
}

for (const one of texts.tidy) {
  test(`KT-03 ${one.name}`, () => {
    assert.equal(trackerText.formatText(one.text), one.tidy);
    assert.equal(trackerText.formatText(one.tidy), one.tidy);
  });
}

test('KT-04 cells are read and written', () => {
  for (const [format, text, wanted] of texts.cells) {
    const { issue, cell } = cellCodec.readCell(text, formatOf(format));
    assert.equal(issue, null);
    assert.equal(cellCodec.writeCell(cell, formatOf(format)), wanted ?? text);
  }
  for (let n = 1; n <= 120; n++) assert.equal(cellCodec.noteOf(cellCodec.noteName(n)), n);
});

for (const [name, format] of Object.entries(TrackerFormat)) {
  test(`KT-04 every cell of ${name} comes back`, () => {
    const effects = Object.values(TrackerEffect).filter((e) => effectLettersHas(format, e));
    const volumes = Object.values(VolumeCommand).filter((v) => v === VolumeCommand.None || v === VolumeCommand.Raw || effectLettersHasVolume(format, v));
    for (const note of [0, 1, 61, 120, 251, 254, 255]) for (const instrument of [0, 1, 99, 255]) for (const command of volumes) {
      const most = command === VolumeCommand.None ? 0 : command === VolumeCommand.Raw ? 255 : effectLettersVolumeMax(format, command);
      for (const effect of effects) {
        const param = effect === TrackerEffect.None ? 0 : effect === TrackerEffect.Speed ? 0x1F : effect === TrackerEffect.Tempo ? 0x20
          : effectLettersIsNumbered(format) ? 0x0A : 0xF3;
        const cell = trackerCell(note, instrument, command, most, effect, param), text = cellCodec.writeCell(cell, format);
        const back = cellCodec.readCell(text, format);
        if (back.issue !== null || JSON.stringify(back.cell) !== JSON.stringify(cell)) assert.fail(`${text}: ${JSON.stringify(cell)} ${JSON.stringify(back)}`);
      }
    }
  });
}

test('KT-05 floats get their shortest decimal', () => {
  assert.equal(texts.floats.length, 2000);
  for (const [bits, wanted] of texts.floats) {
    if (numShortest32(int32BitsToSingle(bits)) !== wanted) assert.fail(`${bits}: ${wanted}, not ${numShortest32(int32BitsToSingle(bits))}`);
    if (singleToInt32Bits(numParse(wanted)) !== bits) assert.fail(`${wanted} does not come back`);
  }
});

const spans = (map) => {
  const all = [map.lines];
  for (let n = 0; n < 4; n++) {
    all.push(map.spanOfPattern(n), map.spanOfInstrument(n), map.spanOfSample(n), map.spanOfSequence(n), map.spanOfChannel(n));
    for (let row = 0; row < 17; row++) all.push(map.lineOfRow(n, row), map.spanOfRow(n, row));
  }
  return JSON.stringify(all);
};

function assertSame(text, a, b) {
  if (said(a.issues) !== said(b.issues)) assert.fail(`${text}\nwhole:\n${said(b.issues)}\nin parts:\n${said(a.issues)}`);
  assert.equal(a.module === null, b.module === null);
  if (a.module !== null) assert.equal(moduleDifferenceFind(a.module, b.module).length, 0);
  assert.equal(spans(a.map), spans(b.map), text);
}

test('KT-06 reading only what changed gives what a whole reading gives', () => {
  let text = texts.edited, before = read(text);
  for (const [old, now] of texts.edits) {
    text = text.replace(old, () => now);
    before = read(text, before);
    assertSame(text, before, read(text));
  }
  text = texts.edited;
  const whole = read(text);
  for (let i = 0; i <= text.length; i++) for (const put of ['{', '}', '\n', '"', '7']) {
    const changed = text.slice(0, i) + put + text.slice(i), one = read(changed, whole);
    assertSame(changed, one, read(changed));
    assertSame(text, read(text, one), whole);
  }
});

test('KT-06 the map finds rows and cells', () => {
  const text = 'tracker 1\nformat it\npattern 3 rows 8 {\n\n  2  1 C-5 01 v64 G04 | 12 ===  # x\n}\npattern 4 rows 4 { 1 2 E-5 }\n';
  const { map } = read(text), at = (span) => text.slice(span.start, span.start + span.length);
  assert.equal(map.lineOfRow(3, 2), 5);
  assert.equal(map.lineOfRow(3, 3), -1);
  assert.equal(map.lineOfRow(4, 1), 7);
  const cell = ['Note', 'Instrument', 'Volume', 'Effect', 'Param'].map((c) => at(map.spanOfCell(3, 2, 1, TrackerColumn[c])));
  assert.equal(cell.join(), 'C-5,01,v64,G,04');
  assert.equal(at(map.spanOfCell(3, 2, 12, TrackerColumn.Note)), '===');
  assert.equal(at(map.spanOfCell(4, 1, 2, TrackerColumn.Note)), 'E-5');
  const place = map.placeAt(text.indexOf('G04'));
  assert.equal([place.pattern, place.row, place.channel, place.line].join(), '3,2,1,5');
  assert.equal(map.lines, 8);
});

test('KT-08 a WAV file says its rate and loops', () => {
  const one = 'file "s/ramp.wav" rate 22050 loop 2..6 ping-pong sustain 0..3';
  const made = trackerImport.toText(read(`tracker 1\nsample 1 "Ab c!" ${one}\nsample 2 file "s/small.wav"\nsample 3 "x" ${one}`).module, 'f');
  assert.equal(made.files.map((f) => f.path).join(), 'f/01-ab-c.wav,f/02-sample.wav');
  const wav = made.files[0].bytes, n = (at) => new DataView(wav.buffer, wav.byteOffset).getInt32(at, true);
  assert.equal([wav.length, n(4), n(24), n(72), n(84), n(88), n(92), n(108), n(112), n(116), n(132)].join(), '152,144,22050,2,0,0,2,1,2,5,16');
  assert.equal([...made.files[1].bytes.slice(44, 50)].join(), '128,138,255,0,127,133');
});

test('words get colours, help and proposals', () => {
  const text = 'tracker 1\nformat it\ninstrument 1 "Bass" {\n  nna fade\n}\npattern 0 rows 8 {\n  0 1 C-5 01 v64 G04 # x\n}\nsequence 1 { 0 }\n';
  const tokens = trackerText.tokens(text), kind = (word) => tokens.find((t) => t.start === text.indexOf(word)).kind;
  for (let i = 1; i < tokens.length; i++) assert.ok(tokens[i].start >= tokens[i - 1].start + tokens[i - 1].length);
  const wanted = { tracker: 'Keyword', '"Bass"': 'Text', nna: 'Option', 'C-5': 'Note', '01': 'Instrument', v64: 'Volume', G04: 'Effect', '# x': 'Comment' };
  for (const [word, name] of Object.entries(wanted)) assert.equal(kind(word), TrackerTokenKind[name], word);
  assert.ok(trackerText.hover(text, text.indexOf('01 v64')).body.includes('Bass'));
  assert.ok(trackerText.hover(text, text.indexOf('G04') + 1).title.startsWith('G'));
  assert.equal(trackerText.complete(text, text.indexOf('fade')).map((c) => c.label).join(), 'cut,continue,off,fade');
  assert.ok(trackerText.complete(text, text.indexOf('G04')).some((c) => c.label === 'A00'));
  assert.ok(trackerText.complete(`${text}pat`, text.length + 3).some((c) => c.label === 'pattern'));
  for (let i = 0; i <= text.length; i++) {
    for (const c of trackerText.complete(text, i)) assert.ok(c.replace.start + c.replace.length >= i && c.replace.start + c.replace.length <= text.length);
    trackerText.hover(text, i);
  }
  assert.ok(trackerText.looksLike('# a\n\n tracker 1'));
  assert.ok(!trackerText.looksLike('track 1'));
});

test('every effect has a help text', () => {
  for (const format of Object.values(TrackerFormat)) {
    const all = trackerEffects.for(format);
    for (const letter of effectLettersAll(format)) assert.ok(all.some((e) => e.letter.startsWith(letter)), letter);
    for (const e of all) assert.ok(e.name.length > 2 && e.help.length > 10 && effectLettersHas(format, e.effect), e.letter);
  }
});

test('a block of cells goes over the clipboard', () => {
  const module = read(texts.edited).module;
  const selection = { pattern: 0, row1: 0, channel1: 1, column1: TrackerColumn.Note, row2: 4, channel2: 2, column2: TrackerColumn.Param };
  const text = cellCodec.writeBlock(module, selection);
  assert.ok(text.startsWith('tracker-cells it 5 2 nivep\n'));
  const block = cellCodec.readBlock(text, TrackerFormat.It);
  assert.equal([block.rows, block.channels, block.fields].join(), '5,2,nivep');
  assert.equal(JSON.stringify(block.cells[0]), JSON.stringify(module.patterns[0].cells[0]));
  const foreign = cellCodec.readBlock('ModPlug Tracker  IT\r\n|C-501v64G04|........A06\r\n|===........|...........\r\n', TrackerFormat.It);
  assert.equal(JSON.stringify(foreign.cells[0]), JSON.stringify(trackerCell(61, 1, VolumeCommand.Volume, 64, TrackerEffect.TonePortamento, 4)));
  assert.equal(foreign.cells[2].note, 255);
  assert.equal(cellCodec.readBlock('hello', TrackerFormat.It), null);
});
