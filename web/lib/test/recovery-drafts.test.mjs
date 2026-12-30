import test from 'node:test';
import assert from 'node:assert/strict';
import {
  copiedVersion, getRecoveryDraft, isOvertaken, listRecoveryDrafts, listTrackerCopies, rememberCopied, removeRecoveryDraft, removeTrackerCopy, saveRecoveryDraft, trackerCopy,
} from '../recovery-drafts.mjs';

class MemoryStorage {
  values = new Map();
  get length() { return this.values.size; }
  key(index) { return [...this.values.keys()][index] ?? null; }
  getItem(key) { return this.values.get(key) ?? null; }
  setItem(key, value) { this.values.set(key, value); }
  removeItem(key) { this.values.delete(key); }
}

test('recovery drafts remain independent per project and file and can be removed', () => {
  const storage = new MemoryStorage();
  saveRecoveryDraft(storage, 'project-a', 'song.amplet', 'unsaved song', 'saved song', 10);
  saveRecoveryDraft(storage, 'project-a', 'lyrics.lrc', 'unsaved words', 'saved words', 20);
  saveRecoveryDraft(storage, 'project-b', 'song.amplet', 'other project', 'other saved project', 30);

  assert.deepEqual(listRecoveryDrafts(storage, 'project-a').map((draft) => draft.path), ['lyrics.lrc', 'song.amplet']);
  assert.equal(getRecoveryDraft(storage, 'project-a', 'song.amplet').text, 'unsaved song');
  assert.equal(getRecoveryDraft(storage, 'project-a', 'song.amplet').baseText, 'saved song');
  assert.equal(getRecoveryDraft(storage, 'project-a', 'missing.amplet'), null);
  removeRecoveryDraft(storage, 'project-a', 'lyrics.lrc');
  assert.deepEqual(listRecoveryDrafts(storage, 'project-a').map((draft) => draft.path), ['song.amplet']);
});

test('a draft that the server has had is old when the server has another text in the same opening', () => {
  const storage = new MemoryStorage();
  saveRecoveryDraft(storage, 'p', 'song.amplet', 'typed', 'saved', 10);
  assert.equal(isOvertaken(getRecoveryDraft(storage, 'p', 'song.amplet'), 'one', 'saved'), false);   // the server never had it: unsaved work
  saveRecoveryDraft(storage, 'p', 'song.amplet', 'typed', 'saved', 11, 'one');
  const draft = getRecoveryDraft(storage, 'p', 'song.amplet');
  assert.equal(isOvertaken(draft, 'one', 'saved'), true);   // undone or reverted there
  assert.equal(isOvertaken(draft, 'one', 'typed'), false);
  assert.equal(isOvertaken(draft, 'two', 'saved'), false);   // the server was started again: it can have lost the text
  assert.equal(isOvertaken(null, 'one', 'saved'), false);
  saveRecoveryDraft(storage, 'p', 'song.amplet', 'typed more', 'saved', 12);
  assert.equal(isOvertaken(getRecoveryDraft(storage, 'p', 'song.amplet'), 'one', 'typed'), false);   // typed on
});

test('a draft remembers the working copy that it made, also when more is typed, and only for this opening of the project', () => {
  const storage = new MemoryStorage(), read = () => getRecoveryDraft(storage, 'p', 'a.txt');
  rememberCopied(storage, 'p', 'a.txt', 'one', 4);
  assert.equal(read(), null);   // no draft: nothing to remember it with
  saveRecoveryDraft(storage, 'p', 'a.txt', 'typed', 'saved', 10);
  assert.equal(copiedVersion(read(), 'one'), null);
  rememberCopied(storage, 'p', 'a.txt', 'one', 4);
  saveRecoveryDraft(storage, 'p', 'a.txt', 'typed more', 'other', 11);
  assert.equal(copiedVersion(read(), 'one'), 4);
  assert.equal(read().baseText, 'saved');
  assert.equal(copiedVersion(read(), 'two'), null);
  assert.equal(copiedVersion(read(), undefined), null);
  removeRecoveryDraft(storage, 'p', 'a.txt');
  saveRecoveryDraft(storage, 'p', 'a.txt', 'again', 'saved', 12);
  assert.equal(copiedVersion(read(), 'one'), null);
});

test('recovery reader rejects malformed or mismatched drafts', () => {
  const storage = new MemoryStorage();
  storage.setItem('ample.source-draft:p:file.txt', '{broken');
  assert.equal(getRecoveryDraft(storage, 'p', 'file.txt'), null);
  storage.setItem('ample.source-draft:p:file.txt', JSON.stringify({ path: 'other.txt', text: 'no', updated: 1 }));
  assert.equal(getRecoveryDraft(storage, 'p', 'file.txt'), null);
});

let made = 0;
const copyOf = (storage, project = 'p', path = 'a.ampletracker') => trackerCopy(() => storage, project, path, () => ++made, () => `id${++made}`);
const textsOf = (storage, project = 'p', path = 'a.ampletracker') => listTrackerCopies(storage, project, path).map((copy) => copy.text);

test('a tracker copy is of one project and one file, and no draft of the source editor', () => {
  const storage = new MemoryStorage();
  copyOf(storage).keep('one', 'saved');
  copyOf(storage, 'q').keep('other project', 'saved');
  copyOf(storage, 'p', 'b.ampletracker').keep('other file', 'saved');
  copyOf(storage, '').keep('no project', 'saved');
  saveRecoveryDraft(storage, 'p', 'a.ampletracker', 'typed', 'saved', 5);
  assert.deepEqual(textsOf(storage), ['one']);
  assert.equal(listTrackerCopies(storage, 'p', 'a.ampletracker')[0].baseText, 'saved');
  assert.deepEqual(textsOf(storage, ''), []);
  assert.deepEqual(listRecoveryDrafts(storage, 'p').map((draft) => draft.text), ['typed']);
});

test('an editor has one copy, with the base of its last text, and leaves those of others', () => {
  const storage = new MemoryStorage(), mine = copyOf(storage), theirs = copyOf(storage);
  mine.keep('one', 'saved');
  mine.keep('two', 'one');
  theirs.keep('theirs', 'saved');
  assert.deepEqual(textsOf(storage), ['theirs', 'two']);
  assert.equal(listTrackerCopies(storage, 'p', 'a.ampletracker')[1].baseText, 'one');
  mine.drop();
  mine.drop();
  assert.deepEqual(textsOf(storage), ['theirs']);
});

test('a copy that two editors know is not removed or replaced when the other one went on with it', () => {
  const storage = new MemoryStorage(), first = copyOf(storage), second = copyOf(storage);
  first.keep('one', 'saved');
  const [found] = listTrackerCopies(storage, 'p', 'a.ampletracker');
  second.adopt(found);
  second.keep('two', 'saved');
  assert.deepEqual(textsOf(storage), ['two']);   // still one copy
  removeTrackerCopy(storage, found);
  first.keep('one more', 'saved');
  first.drop();
  assert.deepEqual(textsOf(storage), ['two']);
  second.drop();
  assert.equal(storage.length, 0);
});

test('a storage that is full, unavailable or damaged gives no error, and what was kept stays', () => {
  const storage = new MemoryStorage(), copy = copyOf(storage);
  copy.keep('one', 'saved');
  storage.setItem('ample.tracker-copy:p:bad', '{broken');
  storage.setItem('ample.tracker-copy:p:worse', 'null');
  const set = storage.setItem;
  storage.setItem = () => { throw new Error('full'); };
  copy.keep('two', 'saved');
  assert.deepEqual(textsOf(storage), ['one']);
  storage.setItem = set;
  copy.drop();
  assert.deepEqual(textsOf(storage), []);
  const none = trackerCopy(() => { throw new Error('switched off'); }, 'p', 'a.ampletracker');
  none.keep('one', 'saved');
  none.drop();
});
