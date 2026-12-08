import test from 'node:test';
import assert from 'node:assert/strict';
import { readFileSync } from 'node:fs';
import { drumVoiceActions, extractVoices, embedVoices, readVoiceFile, isPath, MAX_VOICES } from '../drum-voice-file.mjs';
import { drumVoiceOf } from '../drum-voice.mjs';
import { readSection } from '../sections.mjs';

// The shared corpora of NT9; DrumVoiceFileTests and DrumVoiceBlockTests (C#) read the same files.
const file = JSON.parse(readFileSync(new URL('../../../spec-tests/drum-voice/file.json', import.meta.url), 'utf8'));
const options = JSON.parse(readFileSync(new URL('../../../spec-tests/drum-voice/options.json', import.meta.url), 'utf8'));
const headerOf = (song) => song.split('\n').findIndex((l) => l.trim().startsWith('drum-voice kit'));

test('extract and embed give the songs and files of the corpus, and extract then embed is the same song', () => {
  for (const c of file.cases) {
    const r = c.op === 'extract' ? extractVoices(c.song, headerOf(c.song), c.path, 'kit') : embedVoices(c.song, headerOf(c.song), c.fileText, 'kit');
    assert.equal(Boolean(r.error), Boolean(c.error), c.song);
    if (c.error) continue;
    assert.equal(r.song, c.expectedSong);
    if (c.op === 'extract') {
      assert.equal(r.file, c.expectedFile);
      const back = embedVoices(r.song, headerOf(r.song), r.file, 'kit');
      assert.equal(back.song, c.song, 'round trip');
    }
  }
});

test('the options of a voice give the voices of the corpus', () => {
  for (const c of options.cases) {
    const { section } = readSection([`voice x { ${c.options} }`], 0, 0), parsed = Object.fromEntries(section.params.map((p) => [p.name, p.value]));
    if (c.error) assert.throws(() => drumVoiceOf(parsed, 'x', section.sections), c.options);
    else assert.deepEqual(drumVoiceOf(parsed, 'x', section.sections), c.voice, c.options);
  }
});

test('a file is read as untrusted input and only a relative .ampledrum path counts', () => {
  assert.match(readVoiceFile('voice a { preset 808-hat }\nvoice A { preset 808-hat }\n').problems[0], /twice/);
  assert.match(readVoiceFile(Array.from({ length: MAX_VOICES + 1 }, (_, i) => `voice v${i} { preset 808-hat }`).join('\n')).problems[0], /more than/);
  assert.deepEqual([isPath('drums/a.ampledrum'), isPath('/a.ampledrum'), isPath('C:/a.ampledrum'), isPath('a.ampleseq')], [true, false, false, false]);
});

test('the editors offer Extract and Embed by one rule (twin of DrumVoiceFile.Actions)', () => {
  // the same cases as tests/Ample.Language.Tests/DrumVoiceFileTests.cs
  assert.deepEqual([drumVoiceActions(2, null).extract, drumVoiceActions(2, null).embed], [true, false]);   // voices in the song, no file
  assert.ok(drumVoiceActions(2, null).embedOff.startsWith('Embed in the song is off'));
  assert.deepEqual([drumVoiceActions(0, 'drums/kit.ampledrum').extract, drumVoiceActions(0, 'drums/kit.ampledrum').embed], [false, true]);   // reads a file
  assert.equal(drumVoiceActions(2, 'drums/kit.ampledrum').extract, false);   // voices and a file: Extract would overwrite the link
  assert.deepEqual([drumVoiceActions(0, '  ').extract, drumVoiceActions(0, '  ').embed], [false, false]);   // nothing at all
});
